using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Redeyes
{
// Lets extra mouse buttons (e.g. the side buttons) do what VaM's middle / right mouse buttons do on the desktop.
// The Pan and Orbit maths mirror SuperController.ProcessMouseControl.
public class MouseButtonSelector : MVRScript
{
    // Actions a button can be assigned to. To add one: add a name here and a case in UpdateAction.
    protected const string ActionNone = "None";
    protected const string ActionPan = "Pan Camera (like Middle Mouse)";
    protected const string ActionOrbit = "Orbit Subject (like Right Mouse)";
    protected const string ActionLook = "Look Around (rotate in place)";

    protected const float MaxMouseDelta = 10f;
    protected const float PanSpeed = 0.03f;

    protected class ButtonBinding
    {
        public KeyCode Key;
        public JSONStorableStringChooser Chooser;
        public bool Active;
    }

    protected readonly List<ButtonBinding> bindings = new List<ButtonBinding>();
    protected readonly List<string> actionChoices = new List<string> { ActionNone, ActionPan, ActionOrbit, ActionLook };

    // ---- Setup ----

    public override void Init()
    {
        try
        {
            if (containingAtom.type != "CoreControl" && containingAtom.type != "SessionPluginManager")
            {
                SuperController.LogError($"Please load MouseButtonSelector as a Session or Scene Plugin, not with a '{containingAtom.type}' atom.");
                DestroyImmediate(this);
                return;
            }

            // Defaults: side button 1 (back) orbits like right mouse, side button 2 (forward) pans like middle mouse.
            AddBinding("Left Mouse", KeyCode.Mouse0, ActionNone);
            AddBinding("Right Mouse", KeyCode.Mouse1, ActionNone);
            AddBinding("Side Button 1 (Back)", KeyCode.Mouse3, ActionOrbit);
            AddBinding("Side Button 2 (Forward)", KeyCode.Mouse4, ActionPan);
        }
        catch (Exception e)
        {
            SuperController.LogError("Exception caught: " + e);
        }
    }

    protected void AddBinding(string label, KeyCode key, string defaultAction)
    {
        ButtonBinding binding = new ButtonBinding { Key = key };
        binding.Chooser = new JSONStorableStringChooser(label, actionChoices, defaultAction, label,
            (string action) => { binding.Active = false; });
        binding.Chooser.storeType = JSONStorableParam.StoreType.Full;
        RegisterStringChooser(binding.Chooser);
        CreatePopup(binding.Chooser, false);
        bindings.Add(binding);
    }

    // ---- Per-frame ----

    public void Update()
    {
        try
        {
            CaptureMenuPose();
            bool moved = false;
            foreach (ButtonBinding binding in bindings)
            {
                if (Input.GetKeyDown(binding.Key))
                {
                    // ignore clicks that land on the UI
                    if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) continue;
                    binding.Active = binding.Chooser.val != ActionNone;
                }
                else if (binding.Active)
                {
                    binding.Active = Input.GetKey(binding.Key);
                    if (binding.Active)
                    {
                        UpdateAction(binding);
                        moved = true;
                    }
                }
            }
            if (moved) RestoreMenuPose();
        }
        catch (Exception e)
        {
            SuperController.LogError("Exception caught: " + e);
        }
    }

    public void OnDisable()
    {
        foreach (ButtonBinding binding in bindings) binding.Active = false;
    }

    protected static float ClampedMouse(string axis)
    {
        float v = Mathf.Clamp(Input.GetAxisRaw(axis), -MaxMouseDelta, MaxMouseDelta);
        return Mathf.Abs(v) > 0.01f ? v : 0f;
    }

    protected void UpdateAction(ButtonBinding binding)
    {
        SuperController sc = SuperController.singleton;
        Transform rig = sc.navigationRig;
        Camera cam = sc.MonitorCenterCamera;
        if (rig == null || cam == null) return;

        float dx = ClampedMouse("Mouse X");
        float dy = ClampedMouse("Mouse Y");

        switch (binding.Chooser.val)
        {
            case ActionPan: Pan(sc, rig, cam, dx, dy); break;
            case ActionOrbit: Orbit(sc, rig, cam, dx, dy); break;
            case ActionLook: Look(rig, cam, dx, dy); break;
        }
    }

    // ---- Camera actions ----

    // Middle mouse: slide along the camera's right/up, keeping the rig level; the vertical part goes into playerHeightAdjust.
    protected void Pan(SuperController sc, Transform rig, Camera cam, float dx, float dy)
    {
        if (dx == 0f && dy == 0f) return;
        Vector3 move = (cam.transform.right * -dx + cam.transform.up * -dy) * PanSpeed;
        float vertical = Vector3.Dot(move, rig.up);
        rig.position += move - rig.up * vertical;
        sc.playerHeightAdjust += vertical;
    }

    // Right mouse: yaw and pitch around a point focusDistance in front of the camera.
    protected void Orbit(SuperController sc, Transform rig, Camera cam, float dx, float dy)
    {
        if (sc.MonitorRig != null)
        {
            Vector3 lp = sc.MonitorRig.localPosition;
            lp.x = 0f;
            sc.MonitorRig.localPosition = lp;
        }

        float focus = sc.focusDistance;
        Vector3 camPos = cam.transform.position;
        Vector3 focusPoint = camPos + cam.transform.forward * focus;

        if (dx != 0f) rig.RotateAround(focusPoint, rig.up, dx * 2f);

        if (dy != 0f)
        {
            Vector3 up = rig.up;
            Vector3 dir = (camPos - up * dy * 0.1f * focus - focusPoint).normalized;
            Vector3 move = focusPoint + dir * focus - camPos;
            float vertical = Vector3.Dot(move, up);
            rig.position += move - up * vertical;
            sc.playerHeightAdjust += vertical;
            cam.transform.LookAt(focusPoint);
            ZeroYawAndRoll(cam.transform);
        }
        sc.SyncMonitorRigPosition();
    }

    // Free-look: yaw the rig around the camera, pitch the camera itself (clamped to +-89 degrees).
    protected void Look(Transform rig, Camera cam, float dx, float dy)
    {
        if (dx != 0f) rig.RotateAround(cam.transform.position, rig.up, dx);
        if (dy != 0f)
        {
            Vector3 e = cam.transform.localEulerAngles;
            if (e.x > 180f) e.x -= 360f;
            e.x = Mathf.Clamp(e.x - dy, -89f, 89f);
            cam.transform.localEulerAngles = new Vector3(e.x, 0f, 0f);
        }
    }

    protected static void ZeroYawAndRoll(Transform t)
    {
        Vector3 e = t.localEulerAngles;
        t.localEulerAngles = new Vector3(e.x, 0f, 0f);
    }

    // ---- Menu follow ----
    // VaM places the on-screen menu at the end of its own Update, using the camera as it was then.
    // We move the camera afterwards, so the menu would lag a frame behind and jump. To avoid that, we note
    // where the menu anchor sits relative to the camera before moving, then put it back there afterwards.

    protected Vector3 menuLocalPos, lastMenuLocalPos;
    protected Quaternion menuLocalRot, lastMenuLocalRot;
    protected bool menuPoseValid, menuIsCameraLocked;

    protected void CaptureMenuPose()
    {
        menuPoseValid = false;
        SuperController sc = SuperController.singleton;
        if (sc.MonitorUIAnchor == null || sc.MonitorCenterCamera == null) return;

        Transform cam = sc.MonitorCenterCamera.transform;
        menuLocalPos = cam.InverseTransformPoint(sc.MonitorUIAnchor.position);
        menuLocalRot = Quaternion.Inverse(cam.rotation) * sc.MonitorUIAnchor.rotation;

        // only follow the camera if the menu was camera-locked last frame too (i.e. anchored on the monitor)
        menuIsCameraLocked = (menuLocalPos - lastMenuLocalPos).sqrMagnitude < 1e-6f
            && Quaternion.Angle(menuLocalRot, lastMenuLocalRot) < 0.1f;
        lastMenuLocalPos = menuLocalPos;
        lastMenuLocalRot = menuLocalRot;
        menuPoseValid = true;
    }

    protected void RestoreMenuPose()
    {
        if (!menuPoseValid || !menuIsCameraLocked) return;

        SuperController sc = SuperController.singleton;
        Transform cam = sc.MonitorCenterCamera.transform;
        sc.MonitorUIAnchor.position = cam.TransformPoint(menuLocalPos);
        sc.MonitorUIAnchor.rotation = cam.rotation * menuLocalRot;
        if (sc.MonitorUIAttachPoint != null) sc.MoveMainHUD(sc.MonitorUIAttachPoint);
        HUDAnchor.SetAnchorsToReference();
    }
}
}
