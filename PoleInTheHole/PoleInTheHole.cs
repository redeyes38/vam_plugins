using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using System.Linq;
using SimpleJSON;
using MVR.FileManagementSecure;

namespace Redeyes
{
public class PoleInTheHole : MVRScript
{
    protected class OtherPersonInfo
    {
        public Atom PersonAtom;
        public bool IsFemale;
        public bool enabled;
        public Component ChestTarget;
        public Component MouthTarget;
        public Component VaginaTarget;
        public Component AnusTarget;
        public Component LHandTarget;
        public Component RHandTarget;
        public Component LFootTarget;
        public Component RFootTarget;
        public Trigger ChestTrigger;
        public Trigger MouthTrigger;
        public Trigger VaginaTrigger;
        public Trigger AnusTrigger;
        public Trigger RHandTrigger;
        public Trigger LHandTrigger;
        public Trigger RFootTrigger;
        public Trigger LFootTrigger;
    }
    protected List<OtherPersonInfo> _otherPersons = new List<OtherPersonInfo>();

    // Automatic hand / foot target point, measured from the skeleton so it fits any model size.
    // The joints of the knuckles (hand) or the toe bases (foot) sit at fixed places in the hand/foot rigidbody's local space
    // whatever the pose, so from them we build a small frame:
    //   K = centre of the knuckles / toe bases, F = direction from the rigidbody origin to K (L = its length),
    //   A = across the hand/foot (pinky -> index, small toe -> big toe, W = its length), N = towards the palm / sole.
    // The target point is then K + F*(along*L) + A*(across*W) + N*(depth*W): the three fractions are the same for every model.
    protected class GripFrame
    {
        public bool IsFoot;
        public string Label;
        public Transform Origin;      // the rHand / lHand / rFoot / lFoot rigidbody
        public Transform[] Anchors;   // joints averaged to give K
        public Transform AcrossA;     // index1 / big toe
        public Transform AcrossB;     // pinky1 / small toe
        public bool Valid;
        public float NextRefresh;
        public Vector3 K, F, A, N;
        public Vector3 Line; // unit direction of the line through the knuckle / toe-base joints, local space
        public float L, W;

        public string Fail = "";
        public float MaxLength = 0.4f; // metres: a measured origin-to-knuckle / origin-to-toe distance above this means the wrong joints were matched

        public bool Refresh()
        {
            Valid = false;
            Fail = "missing transform";
            if (Origin == null || AcrossA == null || AcrossB == null || Anchors == null) return false;
            Vector3 sum = Vector3.zero;
            int count = 0;
            foreach (Transform t in Anchors)
            {
                if (t == null) continue;
                sum += Origin.InverseTransformPoint(t.position);
                count++;
            }
            Fail = "no anchors";
            if (count == 0) return false;
            K = sum / count;
            L = K.magnitude;
            Fail = "knuckles/toes too close to the origin (L " + L + ")";
            if (L < 0.005f) return false;
            Fail = "implausible size (L " + (L * 100f).ToString("F1") + " cm, max " + (MaxLength * 100f).ToString("F0") + "): joints are not next to the " + Label;
            if (L > MaxLength) return false;
            F = K / L;
            Vector3 across = Origin.InverseTransformPoint(AcrossA.position) - Origin.InverseTransformPoint(AcrossB.position);
            W = across.magnitude;
            Fail = "across joints too close together (W " + W + ")";
            if (W < 0.005f) return false;
            across -= F * Vector3.Dot(across, F);
            // the line through the knuckle / toe-base joints, in local space: a best-fit line through all the joints
            // (index-to-pinky direction, refined by how far each joint sits along it), pointing the same way as index minus pinky
            Vector3 rawAcross = across;
            Vector3 fit = Vector3.zero;
            foreach (Transform t in Anchors)
            {
                if (t == null) continue;
                Vector3 q = Origin.InverseTransformPoint(t.position) - K;
                fit += Vector3.Dot(q, rawAcross) * q;
            }
            if (fit.sqrMagnitude < 0.0000001f || Vector3.Dot(fit, rawAcross) < 0f) fit = rawAcross;
            Line = fit.normalized;
            Fail = "across is parallel to the finger/toe direction";
            if (across.sqrMagnitude < 0.0000001f) return false;
            Fail = "";
            A = across.normalized;
            N = Vector3.Cross(F, A).normalized;
            // the old manual offsets have the palm / sole on the negative local Y side (Y is "to back of hand/foot")
            if (N.y > 0f) N = -N;
            Valid = true;
            return true;
        }

        public Vector3 Point(float along, float across, float depth)
        {
            return K + F * (along * L) + A * (across * W) + N * (depth * W);
        }
    }
    protected readonly Dictionary<Component, GripFrame> _gripFrames = new Dictionary<Component, GripFrame>();
    protected bool _gripErrorLogged;
    // when on, a hand's entry axis follows the line through its knuckle joints and the rotation sliders only trim it
    protected JSONStorableBool _autoHandRotationJSON = new JSONStorableBool("Auto Hand Rotation", true);
    // turns the hand's entry axis (the line the penis base aligns with); degrees about the hand's local axes
    protected JSONStorableFloat _handRotationXJSON = new JSONStorableFloat("Hand Rotation X [deg]", 0f, -180f, 180f, false);
    protected JSONStorableFloat _handRotationYJSON = new JSONStorableFloat("Hand Rotation Y [deg]", 0f, -180f, 180f, false);
    protected JSONStorableBool _autoGripOffsetJSON =new JSONStorableBool("Auto Hand/Foot Offset", true);
    // fractions of the frame above (see GripFrame); defaults are estimates, "Learn" sets them from the manual sliders
    protected JSONStorableFloat _handGripAlongJSON = new JSONStorableFloat("Hand Grip Along", -0.24f, -1f, 1f, false);
    protected JSONStorableFloat _handGripAcrossJSON = new JSONStorableFloat("Hand Grip Across", 0.37f, -3f, 3f, false);
    protected JSONStorableFloat _handGripDepthJSON = new JSONStorableFloat("Hand Grip Depth", 0.55f, -1f, 1f, false);
    protected JSONStorableBool _footFacePenisJSON = new JSONStorableBool("Foot Target Faces Penis", true);
    protected JSONStorableFloat _footGripAlongJSON = new JSONStorableFloat("Foot Grip Along", -0.2929f, -1f, 1f, false);
    protected JSONStorableFloat _footGripAcrossJSON = new JSONStorableFloat("Foot Grip Across", -0.5503f, -1f, 1f, false);
    protected JSONStorableFloat _footGripDepthJSON = new JSONStorableFloat("Foot Grip Depth", 0.6562f, -1f, 1f, false);
    protected FreeControllerV3 _penisBase;
    protected FreeControllerV3 _penisMid;
    protected FreeControllerV3 _penisTip;
    protected Rigidbody _gen1;
    protected Rigidbody _gen2;
    protected Rigidbody _gen3;
    protected Rigidbody _pelvis;
    protected Rigidbody _chest;
    protected JSONStorableBool _restPoseEnabledJSON = new JSONStorableBool("Resting bend pose", true);
    protected JSONStorableFloat _restAngleFromChestJSON = new JSONStorableFloat("Rest Angle From Chest [deg]", 100, 0f, 180f, false);
    protected FreeControllerV3 _rThighControl;
    protected FreeControllerV3 _lThighControl;
    protected JSONStorableBool _linkThighsJSON = new JSONStorableBool("Link Thighs To Pelvis/Hip", true);
    protected List<FreeControllerV3> _linkedThighs = new List<FreeControllerV3>();
    protected JSONStorableBool _relaxWhenInsideJSON = new JSONStorableBool("Relax Tracking When Inside", false);
    protected JSONStorableBool _showTargetJSON = new JSONStorableBool("Show Target", false);
    protected JSONStorableBool _showSearchAreaJSON = new JSONStorableBool("Show Target Search Area", false);
    protected GameObject _searchAreaPreview;
    protected JSONStorableBool _showAllTargetsJSON = new JSONStorableBool("Show All Targets", false);
    protected readonly List<GameObject> _allTargetMarkers = new List<GameObject>();
    protected GameObject _foundAxisPreview;
    protected JSONStorableBool _showInsideJSON = new JSONStorableBool("Show Inside State", false);
    protected GameObject _insidePreview;
    protected GameObject _insideRadiusPreview;
    protected JSONStorableFloat _insideRadiusJSON = new JSONStorableFloat("Inside Radius [cm]", 6f, 0f, 15f, false);
    protected GameObject _targetPreview;
    protected GameObject _targetCenterPreview;
    protected JSONStorableBool _extendCurveJSON = new JSONStorableBool("Extend Curve Past Target", true);
    protected JSONStorableFloat _curveExtensionJSON = new JSONStorableFloat("Curve Extension Past Target [cm]", 8f, 0f, 30f, false);
    protected JSONStorableString _debugTextJSON = new JSONStorableString("Debug Text", "");
    protected UIDynamicTextField _debugTextField;
    protected float _debugNextUpdate;
    protected JSONStorableBool _showCurveJSON =new JSONStorableBool("Show Target Curve", false);
    protected LineRenderer _curveLine;
    protected bool _curveActive;       // the target curve bend was applied in the last fixed update
    protected bool _curveForcedSide;   // ... and its direction was forced (own hands / mouth)
    protected Vector3 _curveP0, _curveP1, _curveP2;
    protected JSONStorableFloat _maxPenisAngleJSON = new JSONStorableFloat("Max Rotation Hand/Feet [deg]", 25f, 0f, 90f, false);
    protected JSONStorableFloat _maxPenisAngleOrificeJSON = new JSONStorableFloat("Max Rotation Vagina/Mouth [deg]", 40f, 0f, 90f, false);
    protected JSONStorableFloat _transitionTimeJSON = new JSONStorableFloat("Rest / Track Transition Time [s]", 0.5f, 0f, 2f, false);
    protected JSONStorableBool _handRestEnabledJSON = new JSONStorableBool("Ease Into Rest Pose Near Base (Hands)", true);
    protected JSONStorableFloat _handRestDistanceJSON =new JSONStorableFloat("Hand At Rest Distance [cm]", 5f, 0f, 30f, false);
    protected JSONStorableFloat _handRestEaseInJSON = new JSONStorableFloat("Hand Rest Ease-In Distance [cm]", 10f, 0f, 40f, false);
    protected JSONStorableFloat _handRestEaseMinJSON = new JSONStorableFloat("Hand Rest Min Tracking [%]", 50f, 0f, 100f, false);
    protected JSONStorableFloat _restBendAngleJSON =new JSONStorableFloat("Rest Bend Towards Chest [deg]", 22f, -90f, 90f, false);
    protected JSONStorableFloat _targetBendJSON = new JSONStorableFloat("Target Curve Bend", 0.33f, 0f, 1f, false);
    protected JSONStorableFloat _baseAlignMaxHandFootCustomJSON = new JSONStorableFloat("Base Align Max Move Hands/Feet/Custom [cm]", 3f, 0f, 20f, false);
    protected JSONStorableFloat _baseAlignMaxMouthJSON = new JSONStorableFloat("Base Align Max Move Mouth [cm]", 0.1f, 0f, 20f, false);
    protected JSONStorableFloat _baseAlignMaxJSON = new JSONStorableFloat("Base Align Max Move [cm]", 5f, 0f, 20f, false);
    protected JSONStorableFloat _baseAlignSpeedJSON = new JSONStorableFloat("Base Align Speed [cm/s]", 30f, 1f, 50f, false);
    protected bool _baseAlignActive;
    protected Vector3 _baseRestLocal;
    protected Vector3 _baseAlignOffsetLocal;
    protected Vector3 _baseRaiseOffsetLocal;
    protected Vector3 _gen1RestLocal;
    protected Vector3 _smoothedDesiredLocal;
    protected JSONStorableFloat _baseRestCapJSON = new JSONStorableFloat("Base Max Distance From Natural Position [cm]", 6f, 0f, 20f, false);
    protected JSONStorableBool _vaginaRaiseEnabledJSON = new JSONStorableBool("Vagina Base Raise Towards Chest", true);
    protected JSONStorableFloat _vaginaRaiseJSON = new JSONStorableFloat("Vagina Base Raise Towards Chest [cm]", 4f, 0f, 20f, false);
    protected FreeControllerV3.PositionState _baseAlignPrevState;

    protected Component _penisTarget;
    protected Trigger _targetTrigger;
    protected string _targetType;
    protected Vector3 _targetOffset;
    protected float _targetDistance;
    protected Atom _targetAtom = null;

    protected Component _foreskinTarget;
    protected string _foreskintargetType;
    protected Vector3 _foreskintargetOffset;
    protected float _foreskintargetDistance;

    protected float _foreSkinTargetFromBaseDistance;
    protected float _targetTipToBaseDistance;
    protected float _foreSkinTargetEntryOffset = 0;

    protected float A;
    protected float B;
    protected float C;
    protected float D;
    protected float foreskin_amount;
    protected float foreskin_amount_2x;
    protected float foreskin_amount_negative;
    protected float foreskin_Penis_Skin3_amount;
    protected float foreskin_hoodie_amount;

    protected bool _shouldBeInsideTarget;
    protected bool _isInsideTarget;
    protected JSONStorableBool _mouthEnabledJSON = new JSONStorableBool("Target Mouth", true);
    protected JSONStorableBool _chestEnabledJSON = new JSONStorableBool("Target Chest", false);
    protected JSONStorableBool _vaginaEnabledJSON = new JSONStorableBool("Target Vagina", true);
    protected JSONStorableBool _anusEnabledJSON = new JSONStorableBool("Target Anus", false);
    protected JSONStorableBool _rHandEnabledJSON = new JSONStorableBool("Target Right Hand", true);
    protected JSONStorableBool _lHandEnabledJSON = new JSONStorableBool("Target Left Hand", true);
    protected JSONStorableBool _rFootEnabledJSON = new JSONStorableBool("Target Right Foot", false);
    protected JSONStorableBool _lFootEnabledJSON = new JSONStorableBool("Target Left Foot", false);
    protected JSONStorableBool _femaleEnabledJSON = new JSONStorableBool("Target Females", true);
    protected JSONStorableBool _maleEnabledJSON = new JSONStorableBool("Target Males", true);
    protected JSONStorableBool _ForeskinAnyGenderEnabledJSON = new JSONStorableBool("Foreskin On Any Gender", true);

    protected string settings_path = "Saves\\PluginData\\redeyes\\poleinthehole";
    protected string settings_file = "Saves\\PluginData\\redeyes\\poleinthehole\\config.cfg";
    protected JSONStorableBool _foreskinPullEnabledJSON = new JSONStorableBool("Foreskin Enabled and Pullback", false);
    protected JSONStorableFloat _foreskinPullMinAmountJSON = new JSONStorableFloat("Foreskin Pull Distance", 0.04f, 0f, 0.1f, false);
    protected JSONStorableFloat _foreskinPullMaxAmountJSON = new JSONStorableFloat("Foreskin Length Limit", 0.02f, 0f, 0.4f, false);
    protected JSONStorableFloat _foreskinPullHandFromBaseOffsetJSON = new JSONStorableFloat("Pullback Hand Offset", -0.03f, -0.1f, 0.1f, false);
    protected JSONStorableFloat _foreskinPullVagAnusFromBaseOffsetJSON = new JSONStorableFloat("Pullback Vag/Anus Offset", 0.0f, -0.04f, 0.15f, false);
    protected JSONStorableFloat _foreskinPullMouthFromBaseOffsetJSON = new JSONStorableFloat("Pullback Mouth Offset", -0.03f, -0.1f, 0.12f, false);
    protected JSONStorableFloat _foreskinPullChestFromBaseOffsetJSON = new JSONStorableFloat("Pullback Chest Offset", -0.08f, -0.15f, 0.15f, false);
    protected JSONStorableFloat _penisRadiusAmountJSON = new JSONStorableFloat("Penis React Radius", 0.15f, 0.0f, 1.0f, false);
    protected JSONStorableFloat _penisHeightAmountJSON = new JSONStorableFloat("Penis React Height", 0.3f, 0.0f, 1.0f, false);
    protected JSONStorableFloat _penisBehindAmountJSON = new JSONStorableFloat("Penis React Behind", 0.05f, 0.0f, 1.0f, false);
    protected JSONStorableFloat _foreskinRadiusAmountJSON = new JSONStorableFloat("Foreskin React Radius", 0.15f, 0.0f, 1.0f, false);
    protected JSONStorableFloat _morphSpeedJSON = new JSONStorableFloat("Morph speed", 30f, 0.1f, 100.0f, false);

    protected JSONStorableFloat _Penis_Skin3AmountJSON = new JSONStorableFloat("Penis_Skin3 Amount", 1.0f, -0.4f, 2.0f, false);
    protected JSONStorableFloat Frsk_Scale_Point_AmountJson = new JSONStorableFloat("Frsk_Scale_Point Amount", 1.0f, 0.0f, 2.0f, false);
    protected JSONStorableFloat Frsk_Globe_AmountJson = new JSONStorableFloat("Frsk_Globe Amount", 0.32f, 0.0f, 1.0f, false);
    protected JSONStorableFloat GI_big_AmountJson = new JSONStorableFloat("GI_big Amount", -1.0f, -2.0f, 1.0f, false);
    protected JSONStorableFloat GI_small_AmountJson = new JSONStorableFloat("GI_small Amount", 2.0f, 0.0f, 3.0f, false);
    protected JSONStorableFloat PBMFS01_AmountJson = new JSONStorableFloat("PBMFS01 Amount", 1.0f, 0.0f, 2.0f, false);
    protected JSONStorableFloat Hoodie_AmountJson = new JSONStorableFloat("Hoodie, Hoodie Thin & Hoodie Jar Amount", 1f, 0.0f, 2.0f, false);
    protected JSONStorableFloat Hoodie_Fold_Rem_and_jar_Base_AmountJson = new JSONStorableFloat("Hoodie Fold Rem & Jar Base Amount", 1.0f, 0.0f, 2.0f, false);
    protected JSONStorableFloat Hoodie_Retracted_AmountJson = new JSONStorableFloat("Hoodie_Retracted Amount", 1f, 0.0f, 2.0f, false);
    protected JSONStorableFloat Hoodie_Retracted_More_AmountJson = new JSONStorableFloat("Hoodie Retracted More Amount", 1f, 0.0f, 2.0f, false);
    protected JSONStorableFloat Hoodie_Retracted_delay_AmountJson = new JSONStorableFloat("Delay between Retracted mophes", 0.45f, 0.0f, 1.0f, false);

    protected readonly List<Transform> _foreskinUIElements = new List<Transform>();       // shown for every morph type
    protected readonly List<Transform> _foreskinHoodieUIElements = new List<Transform>(); // only used by HOODIE / HOODIE_THIN
    protected readonly List<Transform> _foreskinSkinUIElements = new List<Transform>();   // only used by the other types (PBMFS02-05)
    protected UIDynamicSlider _foreskinRadiusSlider;

    protected static void SetUIListActive(List<Transform> elements, bool active)
    {
        foreach (Transform element in elements)
        {
            if (element != null) element.gameObject.SetActive(active);
        }
    }

    // show or hide the foreskin section of the UI with the "Foreskin Enabled and Pullback" toggle, and within it only the
    // sliders the selected "Foreskin Morphe" actually uses (see the morph code in FixedUpdate)
    protected void SetForeskinUIVisible(bool visible)
    {
        bool hoodie = _foreskinMorpheChooser != null && (_foreskinMorpheChooser.val == "HOODIE" || _foreskinMorpheChooser.val == "HOODIE_THIN");
        visible = visible && _activeTab == TabForeskin && !_foreskinDepsMissing; // the foreskin sliders only show on the foreskin tab, and not without the morph packages
        SetUIListActive(_foreskinUIElements, visible);
        SetUIListActive(_foreskinHoodieUIElements, visible && hoodie);
        bool custom = _foreskinMorpheChooser != null && _foreskinMorpheChooser.val == CustomMorphChoice;
        SetUIListActive(_foreskinSkinUIElements, visible && !hoodie && !custom);
        SetUIListActive(_foreskinCustomUIElements, visible && custom);
        if (_foreskinRadiusSlider != null) _foreskinRadiusSlider.gameObject.SetActive(visible);
        ApplyUIDependencies();
    }

    // Controls that do nothing while some toggle is off are hidden. HideUIWhen registers a control with a condition; the
    // conditions are re-applied after every tab switch and whenever one of their toggles changes (see SetTab).
    protected class UIDependency
    {
        public Transform Element;
        public System.Func<bool> Shown;
    }
    protected readonly List<UIDependency> _uiDependencies = new List<UIDependency>();

    protected T HideUIWhen<T>(T element, System.Func<bool> shown) where T : UIDynamic
    {
        if (element != null) _uiDependencies.Add(new UIDependency { Element = element.transform, Shown = shown });
        return element;
    }

    // only ever hides: showing is up to the tab and foreskin logic, so a control on the other tab stays hidden
    protected void ApplyUIDependencies()
    {
        foreach (UIDependency dependency in _uiDependencies)
        {
            if (dependency.Element != null && !dependency.Shown()) dependency.Element.gameObject.SetActive(false);
        }
    }

    // three tabs: Target (targeting, rest pose, adaptation, pop out), Foreskin and Debug (the show toggles and the printout)
    protected const int TabTarget = 0;
    protected const int TabForeskin = 1;
    protected const int TabDebug = 2;
    protected int _activeTab = TabTarget;
    protected readonly List<Transform> _tabTargetElements = new List<Transform>();   // every Target tab element, both columns
    protected readonly List<Transform> _tabForeskinElements = new List<Transform>(); // Foreskin tab elements that are always shown on that tab
    protected readonly List<Transform> _tabDebugElements = new List<Transform>();    // Debug tab elements, except the printout text (see SetTab)
    protected UIDynamicButton _targetTabButton;
    protected UIDynamicButton _foreskinTabButton;
    protected UIDynamicButton _debugTabButton;

    protected void SetTab(int tab)
    {
        _activeTab = tab;
        SetUIListActive(_tabTargetElements, tab == TabTarget);
        SetUIListActive(_tabForeskinElements, tab == TabForeskin);
        SetUIListActive(_tabDebugElements, tab == TabDebug);
        // the debug printout is on only while the Debug tab is open
        if (_debugTextField != null) _debugTextField.gameObject.SetActive(tab == TabDebug);
        if (_foreskinPullEnabledJSON != null) SetForeskinUIVisible(_foreskinPullEnabledJSON.val);
        Color selected = new Color(0.45f, 0.85f, 0.45f);
        Color idle = new Color(0.85f, 0.85f, 0.85f);
        if (_targetTabButton != null) _targetTabButton.buttonColor = tab == TabTarget ? selected : idle;
        if (_foreskinTabButton != null) _foreskinTabButton.buttonColor = tab == TabForeskin ? selected : idle;
        if (_debugTabButton != null) _debugTabButton.buttonColor = tab == TabDebug ? selected : idle;
        ApplyUIDependencies();
    }

    protected GameObject _tabBar;

    // ---- presets: every registered parameter except the global ones kept in config.cfg (those are deliberately never registered) ----
    protected string preset_path = "Saves\\PluginData\\redeyes\\poleinthehole\\presets";

    protected JSONClass BuildPresetJSON()
    {
        JSONClass data = new JSONClass();
        foreach (string name in GetBoolParamNames()) { if (name == "enabled") continue; data[name] = new JSONData(GetBoolJSONParam(name).val); }
        foreach (string name in GetFloatParamNames()) data[name] = new JSONData(GetFloatJSONParam(name).val);
        foreach (string name in GetStringChooserParamNames()) data[name] = new JSONData(GetStringChooserJSONParam(name).val);
        foreach (string name in GetStringParamNames()) { if (name == "pluginLabel") continue; data[name] = new JSONData(GetStringJSONParam(name).val); }
        return data;
    }

    protected void ApplyPresetJSON(JSONClass data)
    {
        // the custom target atom first: the custom target choices depend on it
        if (_customTargetAtomChooser != null && data[_customTargetAtomChooser.name] != null) _customTargetAtomChooser.val = data[_customTargetAtomChooser.name].Value;
        foreach (string name in GetBoolParamNames()) { if (name != "enabled" && data[name] != null) GetBoolJSONParam(name).val = data[name].AsBool; }
        foreach (string name in GetFloatParamNames()) { if (data[name] != null) GetFloatJSONParam(name).val = data[name].AsFloat; }
        foreach (string name in GetStringChooserParamNames())
        {
            if (_customTargetAtomChooser != null && name == _customTargetAtomChooser.name) continue;
            if (data[name] != null) GetStringChooserJSONParam(name).val = data[name].Value;
        }
        foreach (string name in GetStringParamNames()) { if (name != "pluginLabel" && data[name] != null) GetStringJSONParam(name).val = data[name].Value; }
        SetTab(_activeTab);
    }

    // every registered parameter back to its default; the config.cfg globals are not registered, so they are left alone
    protected void ResetToDefaults()
    {
        try
        {
            foreach (string name in GetBoolParamNames()) { if (name != "enabled") GetBoolJSONParam(name).SetValToDefault(); }
            foreach (string name in GetFloatParamNames()) GetFloatJSONParam(name).SetValToDefault();
            foreach (string name in GetStringChooserParamNames()) GetStringChooserJSONParam(name).SetValToDefault();
            foreach (string name in GetStringParamNames()) { if (name != "pluginLabel") GetStringJSONParam(name).SetValToDefault(); }
            SetTab(_activeTab);
            SuperController.LogMessage("PoleInTheHole: settings reset to defaults");
        }
        catch (Exception e)
        {
            SuperController.LogError($"{nameof(PoleInTheHole)}.{nameof(ResetToDefaults)}: {e}");
        }
    }

    protected void SavePresetDialog()
    {
        try
        {
            if (!FileManagerSecure.DirectoryExists(preset_path)) FileManagerSecure.CreateDirectory(preset_path);
            var browser = SuperController.singleton.fileBrowserUI;
            browser.SetTitle("Save PoleInTheHole preset");
            browser.fileRemovePrefix = null;
            browser.hideExtension = false;
            browser.keepOpen = false;
            browser.fileFormat = "json";
            browser.defaultPath = preset_path;
            browser.showDirs = true;
            browser.shortCuts = null;
            browser.browseVarFilesAsDirectories = false;
            browser.SetTextEntry(true);
            browser.Show(SavePresetToPath);
            browser.ActivateFileNameField();
        }
        catch (Exception e)
        {
            SuperController.LogError($"{nameof(PoleInTheHole)}.{nameof(SavePresetDialog)}: {e}");
        }
    }

    protected void SavePresetToPath(string path)
    {
        try
        {
            if (string.IsNullOrEmpty(path)) return; // cancelled
            if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) path += ".json";
            FileManagerSecure.WriteAllText(path, BuildPresetJSON().ToString("  "));
            SuperController.LogMessage("PoleInTheHole: preset saved to " + path);
        }
        catch (Exception e)
        {
            SuperController.LogError($"{nameof(PoleInTheHole)}.{nameof(SavePresetToPath)}: {e}");
        }
    }

    protected void LoadPresetDialog()
    {
        try
        {
            if (!FileManagerSecure.DirectoryExists(preset_path)) FileManagerSecure.CreateDirectory(preset_path);
            var shortcuts = FileManagerSecure.GetShortCutsForDirectory(preset_path);
            SuperController.singleton.GetMediaPathDialog(LoadPresetFromPath, "json", preset_path, false, true, false, null, false, shortcuts);
        }
        catch (Exception e)
        {
            SuperController.LogError($"{nameof(PoleInTheHole)}.{nameof(LoadPresetDialog)}: {e}");
        }
    }

    protected void LoadPresetFromPath(string path)
    {
        try
        {
            if (string.IsNullOrEmpty(path)) return; // cancelled
            JSONNode parsed = JSON.Parse(FileManagerSecure.ReadAllText(path));
            JSONClass data = parsed == null ? null : parsed.AsObject;
            if (data == null) { SuperController.LogError("PoleInTheHole: not a valid preset file: " + path); return; }
            ApplyPresetJSON(data);
            SuperController.LogMessage("PoleInTheHole: preset loaded from " + path);
        }
        catch (Exception e)
        {
            SuperController.LogError($"{nameof(PoleInTheHole)}.{nameof(LoadPresetFromPath)}: {e}");
        }
    }

    // VaM calls this once the plugin UI has been built (and again if it is rebuilt), like vam-timeline's InitUI
    public override void InitUI()
    {
        base.InitUI();
        try
        {
            if (UITransform == null || _tabBar != null) return;
            CreateTabBar();
            SetTab(_activeTab); // colour the new buttons
        }
        catch (Exception e)
        {
            SuperController.LogError($"{nameof(PoleInTheHole)}.{nameof(InitUI)}: {e}");
        }
    }

    // Builds the tab row inside the script UI's full-width area (above the two columns): a horizontal layout group whose
    // children share the width equally, with one instance of VaM's button prefab per tab.
    protected void CreateTabBar()
    {
        // the plugin UI is inactive during Init, and GetComponentInChildren skips inactive objects unless told otherwise
        MVRScriptUI scriptUI = UITransform != null ? UITransform.GetComponentInChildren<MVRScriptUI>(true) : null;
        if (scriptUI == null || scriptUI.fullWidthUIContent == null)
        {
            SuperController.LogError("PoleInTheHole: full-width UI area not found, tab bar not created");
            return;
        }
        _tabBar = new GameObject("PoleInTheHoleTabs");
        _tabBar.transform.SetParent(scriptUI.fullWidthUIContent, false);
        _tabBar.AddComponent<UnityEngine.UI.LayoutElement>().minHeight = 60f;
        UnityEngine.UI.HorizontalLayoutGroup group = _tabBar.AddComponent<UnityEngine.UI.HorizontalLayoutGroup>();
        group.spacing = 4f;
        group.childForceExpandWidth = true;
        group.childControlWidth = true;
        group.childControlHeight = false;

        _targetTabButton = AddTabButton("Target", TabTarget);
        _foreskinTabButton = AddTabButton("Foreskin", TabForeskin);
        _debugTabButton = AddTabButton("Settings", TabDebug);
    }

    protected UIDynamicButton AddTabButton(string label, int tab)
    {
        Transform t = Instantiate(manager.configurableButtonPrefab.transform, _tabBar.transform, false);
        t.gameObject.SetActive(true);
        UIDynamicButton btn = t.GetComponent<UIDynamicButton>();
        btn.label = label;
        btn.buttonText.fontSize = 26;
        UnityEngine.UI.LayoutElement layout = t.GetComponent<UnityEngine.UI.LayoutElement>();
        if (layout != null) { layout.flexibleWidth = 1f; layout.preferredWidth = 0f; layout.minWidth = 0f; }
        btn.button.onClick.AddListener(() => SetTab(tab));
        return btn;
    }

    // Text readout of what the penis is currently targeting and how it is reacting, refreshed about 5 times a second.
    protected void UpdateDebugPrintout()
    {
        if (_activeTab != TabDebug || _debugTextField == null) return;
        if (Time.unscaledTime < _debugNextUpdate) return;
        _debugNextUpdate = Time.unscaledTime + 0.2f;

        System.Text.StringBuilder sb = new System.Text.StringBuilder();
        sb.AppendLine("<b>This person:</b> " + (containingAtom != null ? containingAtom.uid : "?"));
        if (_penisTarget == null)
        {
            sb.AppendLine("<b>Target:</b> none");
        }
        else
        {
            bool own = _targetAtom == containingAtom;
            bool lookAt = !own || _targetType.EndsWith("Hand") || _targetType == "Mouth";
            sb.AppendLine("<b>Target:</b> " + _targetType + (own ? " (own)" : ""));
            sb.AppendLine("Person: " + (_targetAtom != null ? _targetAtom.uid : "none"));
            sb.AppendLine("Component: " + _penisTarget.name);
            sb.AppendLine("Tip to target: " + (_targetDistance * 100f).ToString("F1") + " cm");
            sb.AppendLine("Offset (cm): " + (_targetOffset * 100f).ToString("F1"));
            sb.AppendLine("Aiming at target: " + (lookAt ? "yes" : "no (own " + _targetType + " is not aimed at)"));
            sb.AppendLine("Inside: geometry " + _shouldBeInsideTarget + ", counted " + _isInsideTarget +
                (_targetTrigger != null ? ", trigger " + (_targetTrigger.active ? "active" : "inactive") : ", no trigger"));
        }
        sb.AppendLine("Pop out detected: " + popOutDetected);
        sb.AppendLine("Inside cylinder: mid " + _tipCylMidInside + " (" + (_tipCylMidOff * 100f).ToString("F1") + " cm off axis), tip " + _tipCylTipInside + " (" + (_tipCylTipOff * 100f).ToString("F1") + " cm off axis)" +
            (_tipCylCorrecting ? ", COLLISION OFF" : ""));
        sb.AppendLine("Adaptation rate now: " + (_effectiveRateJSON != null ? _effectiveRateJSON.val.ToString("F1") : "?"));
        sb.AppendLine();
        sb.AppendLine("<b>Curve:</b> " + (_curveActive ? "active (" + (_curveForcedSide ? "forced side" : "side by height") + ")" : "not applied"));
        if (_penisBase != null)
        {
            sb.AppendLine("Base position/rotation: " + _penisBase.currentPositionState + " / " + _penisBase.currentRotationState);
            sb.AppendLine("Mid/Tip rotation: " + (_penisMid != null ? _penisMid.currentRotationState.ToString() : "?") + " / " + (_penisTip != null ? _penisTip.currentRotationState.ToString() : "?"));
        }
        sb.AppendLine();
        sb.AppendLine("<b>Foreskin target:</b> " + (_foreskinTarget != null ? _foreskintargetType + " of " + (_foreskinTarget.GetComponentInParent<Atom>() != null ? _foreskinTarget.GetComponentInParent<Atom>().uid : "?") + " (" + (_foreSkinTargetFromBaseDistance * 100f).ToString("F1") + " cm from base)" : "none"));
        sb.AppendLine("Foreskin morph: " + (_foreskinPullEnabledJSON.val ? _foreskinMorpheChooser.val : "off"));
        sb.AppendLine();
        sb.AppendLine("<b>Enabled target types:</b>");
        sb.AppendLine("Mouth " + _mouthEnabledJSON.val + ", Chest " + _chestEnabledJSON.val + ", Vagina " + _vaginaEnabledJSON.val + ", Anus " + _anusEnabledJSON.val);
        sb.AppendLine("rHand " + _rHandEnabledJSON.val + ", lHand " + _lHandEnabledJSON.val + ", rFoot " + _rFootEnabledJSON.val + ", lFoot " + _lFootEnabledJSON.val);
        sb.AppendLine("Females " + _femaleEnabledJSON.val + ", Males " + _maleEnabledJSON.val + ", Custom " + (_customTarget != null ? _customTarget.name : "none"));
        sb.AppendLine("Other persons tracked: " + _otherPersons.Count);
        _debugTextJSON.val = sb.ToString();
    }

    // the UI can come up with every element active after a plugin reload, so re-apply the wanted state when one disagrees
    protected void SyncForeskinUIVisibility()
    {
        if (_foreskinMorpheChooser == null || _foreskinPullEnabledJSON == null) return;
        if (UIListMismatch(_tabTargetElements, _activeTab == TabTarget) || UIListMismatch(_tabForeskinElements, _activeTab == TabForeskin)
            || UIListMismatch(_tabDebugElements, _activeTab == TabDebug))
        {
            SetTab(_activeTab);
            return;
        }
        bool visible = _foreskinPullEnabledJSON.val && _activeTab == TabForeskin && !_foreskinDepsMissing;
        bool hoodie = _foreskinMorpheChooser.val == "HOODIE" || _foreskinMorpheChooser.val == "HOODIE_THIN";
        bool custom = _foreskinMorpheChooser.val == CustomMorphChoice;
        if (UIListMismatch(_foreskinHoodieUIElements, visible && hoodie) || UIListMismatch(_foreskinSkinUIElements, visible && !hoodie && !custom)
            || UIListMismatch(_foreskinCustomUIElements, visible && custom) || UIListMismatch(_foreskinUIElements, visible))
        {
            SetForeskinUIVisible(_foreskinPullEnabledJSON.val);
        }
    }

    protected static bool UIListMismatch(List<Transform> elements, bool wanted)
    {
        return elements.Count > 0 && elements[0] != null && elements[0].gameObject.activeSelf != wanted;
    }

    protected JSONStorableStringChooser _foreskinMorpheChooser;
    protected List<string> _foreskinMorpheChoices = new List<string>();

    // "Custom Morph": the user picks any morph of the character and how far it goes at full pull
    protected const string CustomMorphChoice = "Custom Morph";
    protected JSONStorableStringChooser _foreskinCustomMorphChooser = new JSONStorableStringChooser("Foreskin Custom Morph", new List<string>(), "", "Custom Morph");
    protected JSONStorableFloat _foreskinCustomAmountJSON = new JSONStorableFloat("Custom Morph Amount", 0f, -1f, 2f, false);
    protected DAZMorph _customMorph;
    protected string _customMorphName;
    protected float _customMorphOriginalValue; // the picked morph's value from before the plugin took it over
    protected readonly List<Transform> _foreskinCustomUIElements = new List<Transform>(); // only used by "Custom Morph"

    protected JSONStorableBool _penisBasePositionControlJSON;

    protected JSONStorableBool _penisBaseRotationControlJSON;

    protected JSONStorableFloat _minTargetDistanceJSON = new JSONStorableFloat("Min Target Distance [cm]", 50f, 0f, 100f, false);
    protected JSONStorableFloat _minRetargetDistanceJSON = new JSONStorableFloat("Min Retarget Distance [cm]", 10f, 0f, 100f, false);
    protected JSONStorableFloat _effectiveRateJSON = new JSONStorableFloat("Current Adaptation Rate [%/s]", 0f, 0f, 100f, true);
    protected JSONStorableBool _fullRateWithTargetJSON = new JSONStorableBool("Full Adaptation Rate When Inside", true);
    protected JSONStorableFloat _adaptationRateJSON = new JSONStorableFloat("Adaptation Rate [%/s]", 99.9f, 0f, 100f, true);
    protected JSONStorableFloat _tipForceJSON = new JSONStorableFloat("Force Tip To Target", 0f, 0f, 10f, false);
    protected JSONStorableBool _dynamicAdaptionRateJSON = new JSONStorableBool("Dynamic Adaptation Rate", true);
    protected JSONStorableFloat _popOutInsideTimeJSON = new JSONStorableFloat("Pop Out: Inside Time Before Detection [s]", 0.1f, 0f, 2f, false);
    protected JSONStorableFloat _popOutOutsideTimeJSON = new JSONStorableFloat("Pop Out: Outside Time Before Pop Back [s]", 0.1f, 0f, 2f, false);
    protected JSONStorableBool _avoidPopOutJSON =new JSONStorableBool("Avoid Pop Out", true);
    // vagina / anus: when the middle of the penis is inside, the tip has to be inside a (tapered) cylinder projected up into the body too
    protected JSONStorableBool _tipCylEnabledJSON = new JSONStorableBool("Vagina/Anus: Tip Must Follow Mid Inside", true);
    protected JSONStorableFloat _tipCylBottomJSON = new JSONStorableFloat("Inside Cylinder Bottom (Entrance) Radius [cm]", 6f, 0f, 20f, false);
    protected JSONStorableFloat _tipCylTopJSON = new JSONStorableFloat("Inside Cylinder Top Radius [cm]", 11f, 0f, 20f, false);
    protected JSONStorableFloat _mouthOffsetXJSON = new JSONStorableFloat("Mouth Offset X [cm]", 0f, -10f, 10f, false);
    protected JSONStorableFloat _mouthOffsetYJSON = new JSONStorableFloat("Mouth Offset Y [cm]", -1.5f, -10f, 10f, false);
    protected JSONStorableFloat _mouthOffsetZJSON = new JSONStorableFloat("Mouth Offset Z [cm]", 0f, -10f, 10f, false);
    protected JSONStorableFloat _chestOffsetXJSON = new JSONStorableFloat("Chest Offset X [cm]", 0f, -10f, 10f, false);
    protected JSONStorableFloat _chestOffsetYJSON = new JSONStorableFloat("Chest Offset Y [cm]", 10f, -20f, 20f, false);
    protected JSONStorableFloat _chestOffsetZJSON = new JSONStorableFloat("Chest Offset Z [cm]", 14f, -20f, 20f, false);
    protected JSONStorableFloat _vaginaOffsetXJSON = new JSONStorableFloat("Vagina Offset X [cm]", 0f, -10f, 10f, false);
    protected JSONStorableFloat _vaginaOffsetYJSON = new JSONStorableFloat("Vagina Offset Y [cm]", -1f, -10f, 10f, false);
    protected JSONStorableFloat _vaginaOffsetZJSON = new JSONStorableFloat("Vagina Offset Z [cm]", 1f, -10f, 10f, false);
    protected JSONStorableFloat _anusOffsetXJSON = new JSONStorableFloat("Anus Offset X [cm]", 0f, -10f, 10f, false);
    protected JSONStorableFloat _anusOffsetYJSON = new JSONStorableFloat("Anus Offset Y [cm]", 0.3f, -10f, 10f, false);
    protected JSONStorableFloat _anusOffsetZJSON = new JSONStorableFloat("Anus Offset Z [cm]", -3f, -10f, 10f, false);
    protected JSONStorableFloat _handOffsetXJSON = new JSONStorableFloat("Hand Offset X [cm]", 9f, -10f, 10f, false);
    protected JSONStorableFloat _handOffsetYJSON = new JSONStorableFloat("Hand Offset Y [cm]", -3f, -10f, 10f, false);
    protected JSONStorableFloat _handOffsetZJSON = new JSONStorableFloat("Hand Offset Z [cm]", 2f, -10f, 10f, false);
    protected JSONStorableFloat _VRhandOffsetXJSON = new JSONStorableFloat("VR Hand Offset X [cm]", -2f, -10f, 10f, false);
    protected JSONStorableFloat _VRhandOffsetYJSON = new JSONStorableFloat("VR Hand Offset Y [cm]", 0f, -10f, 10f, false);
    protected JSONStorableFloat _VRhandOffsetZJSON = new JSONStorableFloat("VR Hand Offset Z [cm]", -1f, -10f, 10f, false);
    protected JSONStorableFloat _footOffsetXJSON = new JSONStorableFloat("Foot Offset X [cm]", 0f, -10f, 10f, false);
    protected JSONStorableFloat _footOffsetYJSON = new JSONStorableFloat("Foot Offset Y [cm]", -5f, -10f, 10f, false);
    protected JSONStorableFloat _footOffsetZJSON = new JSONStorableFloat("Foot Offset Z [cm]", 9f, -10f, 10f, false);
    protected JSONStorableFloat _customTargetOffsetXJSON = new JSONStorableFloat("Custom Target Offset X [cm]", 0f, -10f, 10f, false);
    protected JSONStorableFloat _customTargetOffsetYJSON = new JSONStorableFloat("Custom Target Offset Y [cm]", 0f, -10f, 10f, false);
    protected JSONStorableFloat _customTargetOffsetZJSON = new JSONStorableFloat("Custom Target Offset Z [cm]", 0f, -10f, 10f, false);
    protected JSONStorableStringChooser _customTargetAtomChooser;
    protected UIDynamicPopup _customTargetAtomPopup;
    protected JSONStorableStringChooser _customTargetChooser;
    protected UIDynamicPopup _customTargetPopup;
    protected Atom _customTargetAtom = null;
    protected Component _customTarget = null;
    protected DAZCharacterSelector Selector;
    protected DAZMorph Frsk_Scale_Point;
    protected DAZMorph Frsk_Globe;
    protected DAZMorph GI_big;
    protected DAZMorph GI_small;
    protected DAZMorph PBMFS01;
    protected DAZMorph Penis_Skin3;

    protected DAZMorph Hoodie;
    protected DAZMorph Hoodie_thin;
    protected DAZMorph Hoodie_Fold_Rem_Base;
    protected DAZMorph Hoodie_Fold_Rem_JaR;
    protected DAZMorph Hoodie_Retracted;
    protected DAZMorph Hoodie_Retracted_More;

    protected Vector3 targetOffset;
    protected float targetDistance;
    protected bool targetWithinDistance;
    protected bool targetIsNearer;

    protected Vector3 offset;
    protected Vector3 axis;
    protected float cylinderProjection;
    protected float lateralDistance;

    protected Vector3 forceVec;
    protected float angularFalloff;
    protected float forceIntesity;
    protected Vector3 torqueVec;
    protected float torqueIntensity;
    protected float adaptationRate;
    protected float minTargetDistance;
    protected float minRetargetDistance;
    protected float distanceFac;
    protected float lerpFac;
    protected bool popOutDetected;

    protected bool isSceneLoaded = false;
    protected bool morphs_got = false;
    protected List<string> _alternateMorphNames = new List<string>();
    protected List<DAZMorph> _alternateMorphs = new List<DAZMorph>();

    // behindAmount is how far behind the base the cylinder reaches; a negative value means the same as in front (the full height).
    // testPoint is the world position of the actual target point (the target's origin plus its offset), not the target's own origin
    public bool IsTargetInCylinder(Vector3 testPoint, Transform BaseTarget, float penisRadiusAmount, float behindAmount = -1f)
    {
        if (behindAmount < 0f) behindAmount = _penisHeightAmountJSON.val;
        // Calculate offset from cylinder bottom to vertex
        offset = testPoint - BaseTarget.position;
        axis = BaseTarget.forward;

        // Project offset onto cylinder axis
        cylinderProjection = Vector3.Dot(offset, axis);

        // Distance from the test point to the cylinder's axis, in all three dimensions. (This used to look at world X and Z only,
        // so with the penis anywhere near horizontal a target far above or below its line still counted as in range.)
        lateralDistance = (offset - axis * cylinderProjection).magnitude;
        return cylinderProjection >= -behindAmount && cylinderProjection <= _penisHeightAmountJSON.val && lateralDistance <= penisRadiusAmount;
    }

    protected void syncCustomTarget()
    {
        if (_penisTarget == _customTarget)
        {
            _penisTarget = null; // reset
        }
        if (string.IsNullOrEmpty(_customTargetAtomChooser.val) || _customTargetAtomChooser.val == "None")
        {
            _customTargetAtom = null;
            _customTarget = null;
        }
        else
        {
            _customTargetAtom = SuperController.singleton.GetAtomByUid(_customTargetAtomChooser.val);
            if (_customTargetAtom == null || _customTargetChooser == null || string.IsNullOrEmpty(_customTargetChooser.val) || _customTargetChooser.val == "None")
            {
                _customTarget = null;
            }
            else
            {
                _customTarget = _customTargetAtom.rigidbodies.FirstOrDefault(rb => rb.name == _customTargetChooser.val);
            }
        }
    }

    protected List<string> getCustomTargetAtomChoices()
    {
        List<string> choices = new List<string>{"None"};
        choices.AddRange(SuperController.singleton.GetAtomUIDsWithRigidbodies());
        return choices;
    }

    protected List<string> getCustomTargetChoices()
    {
        List<string> choices = new List<string>{"None"};
        if (!string.IsNullOrEmpty(_customTargetAtomChooser.val) && _customTargetAtomChooser.val != "None")
        {
            choices.AddRange(SuperController.singleton.GetRigidbodyNamesInAtom(_customTargetAtomChooser.val));
        }
        return choices;
    }

    protected void syncOtherPersonAtoms()
    {
        _penisTarget = null; // reset target
        get_morphs();
        rebuildOtherPersons();
    }

    protected void onAtomUIDsChanged(List<string> uids)
    {
        try
        {
            if (isSceneLoaded)
            {
                _penisTarget = null;
                _foreskinTarget = null;
                rebuildOtherPersons();
            }
        }
        catch (Exception e)
        {
            SuperController.LogError($"{nameof(PoleInTheHole)}.{nameof(onAtomUIDsChanged)}: {e}");
        }
    }

    protected Rigidbody findRigidbody(Atom atom, string rbName)
    {
        return atom.rigidbodies.FirstOrDefault(rb => rb != null && rb.name == rbName);
    }

    protected Trigger findCollisionTrigger(Atom atom, string rbName)
    {
        Rigidbody rb = findRigidbody(atom, rbName);
        if (rb == null) return null;
        CollisionTrigger ct = rb.GetComponent<CollisionTrigger>();
        return ct != null ? ct.trigger : null;
    }

    protected void rebuildOtherPersons()
    {
        _otherPersons.Clear();
        _gripFrames.Clear();
        foreach (Atom personAtom in SuperController.singleton.GetAtoms())
        {
            if (personAtom == null || personAtom.type != "Person") continue;

            OtherPersonInfo personInfo = new OtherPersonInfo();
            personInfo.PersonAtom = personAtom;
            personInfo.IsFemale = IsFemale(personAtom);
            personInfo.enabled = (_femaleEnabledJSON.val && personInfo.IsFemale) || (_maleEnabledJSON.val && !personInfo.IsFemale);
            personInfo.ChestTarget = findRigidbody(personAtom, "chest");
            personInfo.MouthTarget = findRigidbody(personAtom, "LipTrigger");
            personInfo.VaginaTarget = findRigidbody(personAtom, "LabiaTrigger");
            personInfo.AnusTarget = personInfo.VaginaTarget;
            personInfo.RHandTarget = findRigidbody(personAtom, "rHand");
            personInfo.LHandTarget = findRigidbody(personAtom, "lHand");
            personInfo.RFootTarget = findRigidbody(personAtom, "rFoot");
            personInfo.LFootTarget = findRigidbody(personAtom, "lFoot");
            personInfo.MouthTrigger = findCollisionTrigger(personAtom, "MouthTrigger");
            personInfo.VaginaTrigger = findCollisionTrigger(personAtom, "VaginaTrigger");
            personInfo.AnusTrigger = personInfo.VaginaTrigger;

            // atom may still be loading; skip until it is complete (atom list change fires again)
            if (personInfo.ChestTarget == null || personInfo.MouthTarget == null || personInfo.VaginaTarget == null ||
                personInfo.RHandTarget == null || personInfo.LHandTarget == null ||
                personInfo.RFootTarget == null || personInfo.LFootTarget == null) continue;

            _otherPersons.Add(personInfo);
            try
            {
                BuildGripFrames(personInfo);
            }
            catch (Exception e)
            {
                // the automatic hand / foot offset is optional: never let it stop the targets being set up
                SuperController.LogError($"{nameof(PoleInTheHole)}.{nameof(BuildGripFrames)} ({personAtom.uid}): {e}");
            }
        }
    }

    // Every transform by name. Several transforms in an atom can share a joint name (the same joint exists in more than one
    // hierarchy), so each name keeps all of them and FindBone picks the one that sits next to the hand / foot.
    protected static Dictionary<string, List<Transform>> CollectBones(Atom personAtom)
    {
        Dictionary<string, List<Transform>> bones = new Dictionary<string, List<Transform>>();
        foreach (Transform t in personAtom.GetComponentsInChildren<Transform>(true))
        {
            string boneName = t != null ? t.gameObject.name : null;
            if (string.IsNullOrEmpty(boneName)) continue;
            List<Transform> list;
            if (!bones.TryGetValue(boneName, out list)) { list = new List<Transform>(); bones[boneName] = list; }
            list.Add(t);
        }
        return bones;
    }

    // the transform called side+name (first name that exists) that is nearest to 'near'; null when none exists
    protected static Transform FindBone(Dictionary<string, List<Transform>> bones, string side, Transform near, params string[] names)
    {
        foreach (string name in names)
        {
            List<Transform> list;
            if (!bones.TryGetValue(side + name, out list)) continue;
            Transform best = null;
            float bestDistance = float.MaxValue;
            foreach (Transform t in list)
            {
                if (t == null) continue;
                float distance = (t.position - near.position).sqrMagnitude;
                if (distance < bestDistance) { bestDistance = distance; best = t; }
            }
            if (best != null) return best;
        }
        return null;
    }

    protected void BuildGripFrames(OtherPersonInfo personInfo)
    {
        Dictionary<string, List<Transform>> bones = CollectBones(personInfo.PersonAtom);
        foreach (string side in new string[] { "r", "l" })
        {
            Component hand = side == "r" ? personInfo.RHandTarget : personInfo.LHandTarget;
            Component foot = side == "r" ? personInfo.RFootTarget : personInfo.LFootTarget;

            Transform index = hand != null ? FindBone(bones, side, hand.transform, "Index1") : null;
            Transform pinky = hand != null ? FindBone(bones, side, hand.transform, "Pinky1") : null;
            if (hand != null && index != null && pinky != null)
            {
                _gripFrames[hand] = new GripFrame
                {
                    IsFoot = false,
                    MaxLength = 0.3f,
                    Label = personInfo.PersonAtom.uid + " " + side + "Hand",
                    Origin = hand.transform,
                    Anchors = new Transform[] { index, FindBone(bones, side, hand.transform, "Mid1"), FindBone(bones, side, hand.transform, "Ring1"), pinky },
                    AcrossA = index,
                    AcrossB = pinky
                };
            }

            Transform bigToe = foot != null ? FindBone(bones, side, foot.transform, "BigToe1", "BigToe") : null;
            Transform smallToe = foot != null ? FindBone(bones, side, foot.transform, "SmallToe4", "SmallToe3", "SmallToe2", "SmallToe1") : null;
            if (foot != null && bigToe != null && smallToe != null)
            {
                _gripFrames[foot] = new GripFrame
                {
                    IsFoot = true,
                    MaxLength = 0.4f,
                    Label = personInfo.PersonAtom.uid + " " + side + "Foot",
                    Origin = foot.transform,
                    Anchors = new Transform[] { bigToe, smallToe },
                    AcrossA = bigToe,
                    AcrossB = smallToe
                };
            }
        }
    }

    // the measured frame of a hand / foot, refreshed twice a second; null when there is no usable one
    protected GripFrame GetFreshGripFrame(Component target)
    {
        if (target == null) return null;
        GripFrame frame;
        if (!_gripFrames.TryGetValue(target, out frame)) return null;
        if (!frame.Valid || Time.time >= frame.NextRefresh)
        {
            frame.Refresh(); // joints are fixed in the hand/foot's space, so this only needs to catch morph / scale changes
            frame.NextRefresh = Time.time + 0.5f;
        }
        return frame.Valid ? frame : null;
    }

    // the measured direction of the line through a hand's knuckle joints, in the hand's local space; false when it can't be measured
    protected bool TryGetAutoAxis(Component target, out Vector3 axisLocal)
    {
        axisLocal = Vector3.forward;
        GripFrame frame = GetFreshGripFrame(target);
        if (frame == null || frame.IsFoot) return false;
        axisLocal = frame.Line;
        return true;
    }

    // the point on the penis shaft (the line through its joints, base to tip) nearest to a world position
    protected Vector3 ClosestPointOnShaft(Vector3 worldPoint)
    {
        Vector3[] pts = new Vector3[] {
            _gen1 != null ? _gen1.transform.position : _penisTip.transform.position,
            _gen2 != null ? _gen2.transform.position : _penisTip.transform.position,
            _gen3 != null ? _gen3.transform.position : _penisTip.transform.position,
            _penisTip.transform.position };
        Vector3 best = pts[0];
        float bestSqr = float.MaxValue;
        for (int i = 0; i < pts.Length - 1; i++)
        {
            Vector3 seg = pts[i + 1] - pts[i];
            float len2 = seg.sqrMagnitude;
            float t = len2 > 0.0000001f ? Mathf.Clamp01(Vector3.Dot(worldPoint - pts[i], seg) / len2) : 0f;
            Vector3 p = pts[i] + seg * t;
            float d = (worldPoint - p).sqrMagnitude;
            if (d < bestSqr) { bestSqr = d; best = p; }
        }
        return best;
    }

    // the measured target point of a hand / foot in its local space (metres), false when there is no usable frame for it
    protected bool TryGetAutoOffset(Component target, out Vector3 autoOffset)
    {
        autoOffset = Vector3.zero;
        GripFrame frame = GetFreshGripFrame(target);
        if (frame == null) return false;
        if (!frame.IsFoot)
        {
            autoOffset = frame.Point(_handGripAlongJSON.val, _handGripAcrossJSON.val, _handGripDepthJSON.val);
            return true;
        }
        float along = _footGripAlongJSON.val, across = _footGripAcrossJSON.val, depth = _footGripDepthJSON.val;
        autoOffset = frame.Point(along, across, depth);
        if (_footFacePenisJSON.val && _penisTip != null)
        {
            // Turn the point around the foot's long axis (F) to the side nearest the penis: the sole or either side of the foot,
            // never the top. The distance from the axis stays what the across / depth sliders give.
            Vector3 axisPoint = frame.K + frame.F * (along * frame.L);
            float radius = new Vector2(across, depth).magnitude * frame.W;
            if (radius > 0.0001f)
            {
                Vector3 shaftPoint = ClosestPointOnShaft(frame.Origin.TransformPoint(axisPoint));
                Vector3 toPenis = frame.Origin.InverseTransformPoint(shaftPoint) - axisPoint;
                toPenis -= frame.F * Vector3.Dot(toPenis, frame.F);
                if (toPenis.sqrMagnitude > 0.000001f)
                {
                    toPenis.Normalize();
                    float dn = Vector3.Dot(toPenis, frame.N);
                    float da = Vector3.Dot(toPenis, frame.A);
                    // on the top half: slide to the nearer side instead of going over the top
                    if (dn < 0f) toPenis = da >= 0f ? frame.A : -frame.A;
                    autoOffset = axisPoint + toPenis * radius;
                }
            }
        }
        return true;
    }

    // Sets the grip fractions so that the measured point lands exactly on the manual slider offset for this hand / foot.
    // Use it on a model where the manual sliders look right; every other model then follows.
    protected void LearnGripFromSliders(bool foot)
    {
        GripFrame frame = null;
        string type = null;
        if (_penisTarget != null && _gripFrames.TryGetValue(_penisTarget, out frame) && frame.IsFoot == foot) type = _targetType;
        else frame = null;
        if (frame == null)
        {
            foreach (OtherPersonInfo personInfo in _otherPersons)
            {
                Component c = foot ? personInfo.RFootTarget : personInfo.RHandTarget;
                if (c != null && _gripFrames.TryGetValue(c, out frame)) { type = foot ? "rFoot" : "rHand"; break; }
            }
        }
        if (frame == null || type == null) { SuperController.LogError("PoleInTheHole: no " + (foot ? "foot" : "hand") + " with a measurable skeleton found to learn from"); return; }
        frame.Refresh();
        if (!frame.Valid) { SuperController.LogError("PoleInTheHole: could not measure " + frame.Label); return; }

        Vector3 d = GetOffset(type) - frame.K;
        float along = Mathf.Clamp(Vector3.Dot(d, frame.F) / frame.L, -1f, 1f);
        float across = Mathf.Clamp(Vector3.Dot(d, frame.A) / frame.W, -1f, 1f);
        float depth = Mathf.Clamp(Vector3.Dot(d, frame.N) / frame.W, -1f, 1f);
        if (foot) { _footGripAlongJSON.val = along; _footGripAcrossJSON.val = across; _footGripDepthJSON.val = depth; }
        else { _handGripAlongJSON.val = along; _handGripAcrossJSON.val = across; _handGripDepthJSON.val = depth; }
        SuperController.LogMessage("PoleInTheHole: learned " + (foot ? "foot" : "hand") + " grip from " + frame.Label +
            " along " + along.ToString("F2") + " across " + across.ToString("F2") + " depth " + depth.ToString("F2"));
    }

    // Prints the measured frame of every hand and foot next to the manual offset, to check the automatic offset against what looks right
    protected void LogGripFrames()
    {
        EmitDebug(BuildGripDebug());
    }

    // Puts a debug text in the message log and on the clipboard, so it can be pasted straight into a bug report
    protected void EmitDebug(string text)
    {
        try { GUIUtility.systemCopyBuffer = text; } catch (Exception) { }
        SuperController.LogMessage(text);
    }

    protected string BuildGripDebug()
    {
        System.Text.StringBuilder sb = new System.Text.StringBuilder("PoleInTheHole grip debug (all lengths in cm)\n");
        try
        {
            sb.AppendLine("auto " + _autoGripOffsetJSON.val + ", frames " + _gripFrames.Count + ", persons " + _otherPersons.Count +
                ", penis tip " + (_penisTip != null) + ", gen1 " + (_gen1 != null) + ", minTargetDistance " + _minTargetDistanceJSON.val +
                ", radius " + (_penisRadiusAmountJSON.val * 100f).ToString("F1") + ", height " + (_penisHeightAmountJSON.val * 100f).ToString("F1") + ", behind " + (_penisBehindAmountJSON.val * 100f).ToString("F1"));
            sb.AppendLine("grip fractions: hand along/across/depth " + _handGripAlongJSON.val.ToString("F2") + "/" + _handGripAcrossJSON.val.ToString("F2") + "/" + _handGripDepthJSON.val.ToString("F2") +
                ", foot " + _footGripAlongJSON.val.ToString("F2") + "/" + _footGripAcrossJSON.val.ToString("F2") + "/" + _footGripDepthJSON.val.ToString("F2"));
            sb.AppendLine("current target: " + (_penisTarget != null ? _targetType + " " + _penisTarget.name : "none"));
            bool firstPerson = true;
            foreach (OtherPersonInfo personInfo in _otherPersons)
            {
                sb.AppendLine("--- person " + personInfo.PersonAtom.uid + " (female " + personInfo.IsFemale + ", enabled " + personInfo.enabled + ", active " + IsAtomActive(personInfo.PersonAtom) + ")");
                if (firstPerson)
                {
                    // which bone names exist, to fix the name lookup if a frame could not be built
                    List<string> names = new List<string>();
                    int transformCount = 0;
                    foreach (Transform t in personInfo.PersonAtom.GetComponentsInChildren<Transform>(true))
                    {
                        transformCount++;
                        string n = t.gameObject.name;
                        if ((n.IndexOf("Index", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Pinky", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            n.IndexOf("Toe", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Mid", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            n.IndexOf("Ring", StringComparison.OrdinalIgnoreCase) >= 0) && !names.Contains(n)) names.Add(n);
                    }
                    names.Sort();
                    sb.AppendLine("transforms in this atom: " + transformCount + "; finger/toe names: " + string.Join(", ", names.ToArray()));
                    // every copy of a joint name with its hierarchy path and distance to the rigidbody it should be next to
                    foreach (Transform t in personInfo.PersonAtom.GetComponentsInChildren<Transform>(true))
                    {
                        string n = t.gameObject.name;
                        bool isHandJoint = n == "rIndex1" || n == "rPinky1";
                        bool isFootJoint = n == "rBigToe" || n == "rBigToe1" || n == "rSmallToe4";
                        if (!isHandJoint && !isFootJoint) continue;
                        Transform reference = (isHandJoint ? personInfo.RHandTarget : personInfo.RFootTarget).transform;
                        string path = n;
                        Transform p = t.parent;
                        for (int depth = 0; depth < 4 && p != null; depth++) { path = p.gameObject.name + "/" + path; p = p.parent; }
                        sb.AppendLine("  copy of " + n + ": " + path + " , " + ((t.position - reference.position).magnitude * 100f).ToString("F1") + " cm from " + reference.name);
                    }
                    firstPerson = false;
                }
                foreach (KeyValuePair<Component, string> entry in new KeyValuePair<Component, string>[] {
                    new KeyValuePair<Component, string>(personInfo.RHandTarget, "rHand"), new KeyValuePair<Component, string>(personInfo.LHandTarget, "lHand"),
                    new KeyValuePair<Component, string>(personInfo.RFootTarget, "rFoot"), new KeyValuePair<Component, string>(personInfo.LFootTarget, "lFoot") })
                {
                    GripFrame frame;
                    if (entry.Key == null || !_gripFrames.TryGetValue(entry.Key, out frame))
                    {
                        sb.AppendLine(entry.Value + ": NO FRAME (finger/toe bones not found by name)");
                        continue;
                    }
                    frame.Refresh();
                    if (!frame.Valid) { sb.AppendLine(entry.Value + ": MEASUREMENT FAILED: " + frame.Fail); continue; }
                    Vector3 auto;
                    bool ok = TryGetAutoOffset(entry.Key, out auto);
                    Vector3 manual = GetOffset(entry.Value);
                    Transform rb = entry.Key.transform;
                    sb.AppendLine(entry.Value + ": rb scale " + rb.lossyScale.ToString("F2") + " L " + (frame.L * 100f).ToString("F1") + " W " + (frame.W * 100f).ToString("F1") +
                        " K " + (frame.K * 100f).ToString("F1") + " F " + frame.F.ToString("F2") + " A " + frame.A.ToString("F2") + " N " + frame.N.ToString("F2") +
                        (Mathf.Abs(frame.N.y) < 0.3f ? " (WARNING: palm/sole direction unreliable)" : ""));
                    sb.AppendLine("    auto offset " + (auto * 100f).ToString("F1") + " (ok " + ok + "), manual offset " + (manual * 100f).ToString("F1") + ", difference " + ((auto - manual).magnitude * 100f).ToString("F1"));
                    if (!frame.IsFoot)
                    {
                        sb.AppendLine("    knuckle line (local) " + frame.Line.ToString("F2") + ", angle from local Z " + Vector3.Angle(frame.Line, Vector3.forward).ToString("F1") +
                            " deg, entry axis used " + GetEntryAxisLocal(entry.Value, entry.Key).ToString("F2") + " (auto rotation " + _autoHandRotationJSON.val + ")");
                    }
                    if (_penisTip != null && _gen1 != null)
                    {
                        Vector3 autoWorld = rb.TransformPoint(auto);
                        Vector3 manualWorld = rb.TransformPoint(manual);
                        float autoDist = (_penisTip.transform.position - autoWorld).magnitude;
                        float manualDist = (_penisTip.transform.position - manualWorld).magnitude;
                        sb.AppendLine("    tip distance: auto " + (autoDist * 100f).ToString("F1") + ", manual " + (manualDist * 100f).ToString("F1") +
                            "; in cylinder: auto " + IsTargetInCylinder(autoWorld, _gen1.transform, _penisRadiusAmountJSON.val, _penisBehindAmountJSON.val) +
                            ", manual " + IsTargetInCylinder(manualWorld, _gen1.transform, _penisRadiusAmountJSON.val, _penisBehindAmountJSON.val) +
                            ", origin " + IsTargetInCylinder(rb.position, _gen1.transform, _penisRadiusAmountJSON.val, _penisBehindAmountJSON.val));
                    }
                }
            }
        }
        catch (Exception e)
        {
            sb.AppendLine("LOG ERROR: " + e);
        }
        return sb.ToString();
    }

    protected static string DbgV(Vector3 v) { return "(" + v.x.ToString("F3") + ", " + v.y.ToString("F3") + ", " + v.z.ToString("F3") + ")"; }
    protected static string DbgName(UnityEngine.Object o) { return o == null ? "null" : o.name; }

    // Everything that can be captured in one block: every saved setting, the runtime state, the scene's persons and the grip measurements.
    protected void DumpAllDebug()
    {
        System.Text.StringBuilder sb = new System.Text.StringBuilder();
        try
        {
            sb.AppendLine("===== PoleInTheHole FULL DEBUG DUMP =====");
            sb.AppendLine("time " + Time.time.ToString("F2") + ", this person " + (containingAtom != null ? containingAtom.uid : "?") + ", sceneLoaded " + isSceneLoaded + ", morphs_got " + morphs_got +
                ", foreskinDepsMissing " + _foreskinDepsMissing + ", activeTab " + _activeTab);

            // all registered settings, generically, so none are missed
            sb.AppendLine();
            sb.AppendLine("--- SETTINGS (floats) ---");
            List<string> names = new List<string>(GetFloatParamNames()); names.Sort();
            foreach (string n in names) { JSONStorableFloat f = GetFloatJSONParam(n); if (f != null) sb.AppendLine(n + " = " + f.val.ToString("0.####") + "  [default " + f.defaultVal.ToString("0.####") + "]" + (f.val != f.defaultVal ? "  *CHANGED*" : "")); }
            sb.AppendLine("--- SETTINGS (bools) ---");
            names = new List<string>(GetBoolParamNames()); names.Sort();
            foreach (string n in names) { JSONStorableBool b = GetBoolJSONParam(n); if (b != null) sb.AppendLine(n + " = " + b.val + "  [default " + b.defaultVal + "]" + (b.val != b.defaultVal ? "  *CHANGED*" : "")); }
            sb.AppendLine("--- SETTINGS (strings / choosers) ---");
            names = new List<string>(GetStringParamNames()); names.Sort();
            foreach (string n in names) { JSONStorableString t = GetStringJSONParam(n); if (t != null && n != "Debug Text") sb.AppendLine(n + " = " + t.val); }
            names = new List<string>(GetStringChooserParamNames()); names.Sort();
            foreach (string n in names) { JSONStorableStringChooser c = GetStringChooserJSONParam(n); if (c != null) sb.AppendLine(n + " = " + c.val); }

            // targeting
            sb.AppendLine();
            sb.AppendLine("--- TARGET ---");
            sb.AppendLine("target " + (_penisTarget != null ? _targetType + " / " + _penisTarget.name : "none") + ", atom " + (_targetAtom != null ? _targetAtom.uid : "none") +
                ", own " + (_targetAtom == containingAtom) + ", distance " + (_targetDistance * 100f).ToString("F1") + " cm, offset(cm) " + DbgV(_targetOffset * 100f) +
                ", tipToBase " + (_targetTipToBaseDistance * 100f).ToString("F1") + " cm");
            sb.AppendLine("inside: should " + _shouldBeInsideTarget + ", counted " + _isInsideTarget + ", trigger " + (_targetTrigger != null ? (_targetTrigger.active ? "active" : "inactive") : "none"));
            sb.AppendLine("last candidate: withinDistance " + targetWithinDistance + ", isNearer " + targetIsNearer + ", targetDistance " + (targetDistance * 100f).ToString("F1") + " cm, targetOffset " + DbgV(targetOffset * 100f) +
                ", onlyUpgrade " + _onlyUpgradeTarget);
            sb.AppendLine("cylinder: offset " + DbgV(offset) + ", axis " + DbgV(axis) + ", projection " + cylinderProjection.ToString("F3") + ", lateral " + lateralDistance.ToString("F3"));
            sb.AppendLine("force " + DbgV(forceVec) + " (intensity " + forceIntesity.ToString("F3") + ", angularFalloff " + angularFalloff.ToString("F3") + "), torque " + DbgV(torqueVec) + " (intensity " + torqueIntensity.ToString("F3") + ")");
            sb.AppendLine("adaptation rate " + adaptationRate.ToString("F2") + ", distanceFac " + distanceFac.ToString("F3") + ", lerpFac " + lerpFac.ToString("F3") + ", minTarget " + (minTargetDistance * 100f).ToString("F1") + " cm, minRetarget " + (minRetargetDistance * 100f).ToString("F1") + " cm");
            sb.AppendLine("pop out: detected " + popOutDetected + ", armed " + _popOutArmed + ", target " + DbgName(_popOutTarget) + ", insideTime " + _popOutInsideTime.ToString("F2") + ", outsideTime " + _popOutOutsideTime.ToString("F2") + ", hold " + _popOutHold.ToString("F2"));
            sb.AppendLine("vagina/anus aim: depth up the entry axis " + (_orificeAimDepth * 100f).ToString("F1") + " cm, aim point " + DbgV(_orificeAimPoint) +
                (_penisTarget != null ? ", entrance " + DbgV(_penisTarget.transform.TransformPoint(_targetOffset)) : "") +
                (_gen1 != null ? ", Gen1 forward " + DbgV(_gen1.transform.forward) + ", Gen3 forward " + DbgV(_gen3.transform.forward) : ""));
            sb.AppendLine("inside cylinder direction reference: " + DbgName(_tipCylBodyRef) + (_tipCylBodyRef != null ? " at " + DbgV(_tipCylBodyRef.position) : ""));
            sb.AppendLine("inside cylinder: valid " + _tipCylValid +", height " + (_tipCylHeight * 100f).ToString("F1") + " cm, base " + DbgV(_tipCylBase) + ", axis " + DbgV(_tipCylAxis) +
                ", midInside " + _tipCylMidInside + " (depth " + (_tipCylMidDepth * 100f).ToString("F1") + " cm, off axis " + (_tipCylMidOff * 100f).ToString("F1") + " cm), tipInside " + _tipCylTipInside +
                " (depth " + (_tipCylTipDepth * 100f).ToString("F1") + " cm, off axis " + (_tipCylTipOff * 100f).ToString("F1") + " cm), correcting (collision off) " + _tipCylCorrecting + ", offTime " + _tipCylOffTime.ToString("F2") +
                ", detectCollisions gen1/2/3 " + (_gen1 != null && _gen1.detectCollisions) + "/" + (_gen2 != null && _gen2.detectCollisions) + "/" + (_gen3 != null && _gen3.detectCollisions));
            sb.AppendLine("transition: wasLooking " + _wasLookingAtTarget + ", timer " + _transitionTimer.ToString("F2"));
            sb.AppendLine("custom target: atom " + (_customTargetAtom != null ? _customTargetAtom.uid : "none") + ", target " + DbgName(_customTarget));

            // curve and base
            sb.AppendLine();
            sb.AppendLine("--- CURVE / BASE ---");
            sb.AppendLine("curve active " + _curveActive + ", forcedSide " + _curveForcedSide + ", P0 " + DbgV(_curveP0) + ", P1 " + DbgV(_curveP1) + ", P2 " + DbgV(_curveP2));
            sb.AppendLine("baseAlign active " + _baseAlignActive + ", prevState " + _baseAlignPrevState + ", restLocal " + DbgV(_baseRestLocal) + ", alignOffset " + DbgV(_baseAlignOffsetLocal) +
                ", raiseOffset " + DbgV(_baseRaiseOffsetLocal) + ", gen1Rest " + DbgV(_gen1RestLocal) + ", smoothedDesired " + DbgV(_smoothedDesiredLocal));
            foreach (FreeControllerV3 fc in new FreeControllerV3[] { _penisBase, _penisMid, _penisTip, _rThighControl, _lThighControl })
            {
                if (fc == null) { sb.AppendLine("controller: null"); continue; }
                sb.AppendLine(fc.name + ": pos state " + fc.currentPositionState + ", rot state " + fc.currentRotationState + ", pos " + DbgV(fc.transform.position) + ", rot " + DbgV(fc.transform.eulerAngles) +
                    ", linkedTo " + DbgName(fc.linkToRB));
            }
            if (_pelvis != null)
            {
                Vector3 frameOrigin = BaseRestFrameOrigin();
                sb.AppendLine("BaseRestFrameOrigin " + DbgV(frameOrigin) + ", distance to pelvis " + ((frameOrigin - _pelvis.transform.position).magnitude * 100f).ToString("F1") + " cm" +
                    (_penisBase != null ? ", to base controller " + ((frameOrigin - _penisBase.transform.position).magnitude * 100f).ToString("F1") + " cm" : "") +
                    (FindThighControls() ? "" : " (thigh controls NOT found)") +
                    (FindThighControls() && _rThighBody != null && _lThighBody != null ? ", thigh controls are " +
                        (((_rThighControl.transform.position + _lThighControl.transform.position) * 0.5f - (_rThighBody.position + _lThighBody.position) * 0.5f).magnitude * 100f).ToString("F1") + " cm from the real thighs (trusted up to " + (ThighControlMaxStray * 100f).ToString("F0") + ")" : ""));
                sb.AppendLine("pelvis forward " + DbgV(_pelvis.transform.forward) + ", up " + DbgV(_pelvis.transform.up));
            }
            if (containingAtom != null)
            {
                foreach (string cn in new string[] { "hipControl", "pelvisControl", "chestControl" })
                {
                    FreeControllerV3 c = containingAtom.freeControllers.FirstOrDefault(fc => fc.name == cn);
                    if (c != null) sb.AppendLine(cn + ": pos state " + c.currentPositionState + ", rot state " + c.currentRotationState + ", pos " + DbgV(c.transform.position) + ", rot " + DbgV(c.transform.eulerAngles));
                }
                foreach (string rn in new string[] { "hip", "rThigh", "lThigh", "rShin", "lShin" })
                {
                    Rigidbody r = containingAtom.rigidbodies.FirstOrDefault(x => x.name == rn);
                    if (r != null) sb.AppendLine("body " + rn + ": pos " + DbgV(r.position) + ", rot " + DbgV(r.rotation.eulerAngles));
                }
            }
            foreach (Rigidbody rb in new Rigidbody[] { _pelvis, _chest, _gen1, _gen2, _gen3 })
            {
                if (rb == null) { sb.AppendLine("rigidbody: null"); continue; }
                sb.AppendLine(rb.name + ": pos " + DbgV(rb.position) + ", rot " + DbgV(rb.rotation.eulerAngles) + ", scale " + DbgV(rb.transform.lossyScale));
            }

            // foreskin
            sb.AppendLine();
            sb.AppendLine("--- FORESKIN ---");
            sb.AppendLine("target " + (_foreskinTarget != null ? _foreskintargetType + " / " + _foreskinTarget.name : "none") + ", fromBase " + (_foreSkinTargetFromBaseDistance * 100f).ToString("F1") + " cm, dist " + (_foreskintargetDistance * 100f).ToString("F1") +
                " cm, offset " + DbgV(_foreskintargetOffset) + ", entryOffset " + _foreSkinTargetEntryOffset.ToString("F3"));
            sb.AppendLine("A " + A.ToString("F3") + ", B " + B.ToString("F3") + ", C " + C.ToString("F3") + ", D " + D.ToString("F3"));
            sb.AppendLine("amount " + foreskin_amount.ToString("F3") + ", 2x " + foreskin_amount_2x.ToString("F3") + ", negative " + foreskin_amount_negative.ToString("F3") + ", Penis_Skin3 " + foreskin_Penis_Skin3_amount.ToString("F3") + ", hoodie " + foreskin_hoodie_amount.ToString("F3"));
            sb.AppendLine("custom morph " + (_customMorphName ?? "none") + " (original " + _customMorphOriginalValue.ToString("F3") + ")");
            foreach (DAZMorph m in new DAZMorph[] { Frsk_Scale_Point, Frsk_Globe, GI_big, GI_small, PBMFS01, Penis_Skin3, Hoodie, Hoodie_thin, Hoodie_Fold_Rem_Base, Hoodie_Fold_Rem_JaR, Hoodie_Retracted, Hoodie_Retracted_More, _customMorph })
            {
                if (m != null) sb.AppendLine("morph " + m.displayName + " = " + m.morphValue.ToString("F3"));
            }

            // scene
            sb.AppendLine();
            sb.AppendLine("--- ATOMS IN SCENE ---");
            if (SuperController.singleton != null)
            {
                foreach (Atom a in SuperController.singleton.GetAtoms())
                {
                    sb.AppendLine(a.uid + " (" + a.type + ") on " + a.on + (a == containingAtom ? "  <- this plugin" : ""));
                }
            }
            sb.AppendLine();
            sb.AppendLine("--- TRACKED OTHER PERSONS (" + _otherPersons.Count + ") ---");
            foreach (OtherPersonInfo pi in _otherPersons)
            {
                sb.AppendLine(pi.PersonAtom.uid + ": female " + pi.IsFemale + ", enabled " + pi.enabled + ", active " + IsAtomActive(pi.PersonAtom));
                foreach (KeyValuePair<string, Component> e in new KeyValuePair<string, Component>[] {
                    new KeyValuePair<string, Component>("chest", pi.ChestTarget), new KeyValuePair<string, Component>("mouth", pi.MouthTarget), new KeyValuePair<string, Component>("vagina", pi.VaginaTarget),
                    new KeyValuePair<string, Component>("anus", pi.AnusTarget), new KeyValuePair<string, Component>("rHand", pi.RHandTarget), new KeyValuePair<string, Component>("lHand", pi.LHandTarget),
                    new KeyValuePair<string, Component>("rFoot", pi.RFootTarget), new KeyValuePair<string, Component>("lFoot", pi.LFootTarget) })
                {
                    if (e.Value == null) { sb.AppendLine("   " + e.Key + ": NO TARGET"); continue; }
                    float d = _penisTip != null ? (_penisTip.transform.position - e.Value.transform.position).magnitude * 100f : -1f;
                    sb.AppendLine("   " + e.Key + " (" + e.Value.name + "): pos " + DbgV(e.Value.transform.position) + ", tip distance " + d.ToString("F1") + " cm, activeInHierarchy " + e.Value.gameObject.activeInHierarchy);
                }
                sb.AppendLine("   triggers active: chest " + (pi.ChestTrigger != null && pi.ChestTrigger.active) + ", mouth " + (pi.MouthTrigger != null && pi.MouthTrigger.active) + ", vagina " + (pi.VaginaTrigger != null && pi.VaginaTrigger.active) +
                    ", anus " + (pi.AnusTrigger != null && pi.AnusTrigger.active) + ", rHand " + (pi.RHandTrigger != null && pi.RHandTrigger.active) + ", lHand " + (pi.LHandTrigger != null && pi.LHandTrigger.active) +
                    ", rFoot " + (pi.RFootTrigger != null && pi.RFootTrigger.active) + ", lFoot " + (pi.LFootTrigger != null && pi.LFootTrigger.active));
            }
            sb.AppendLine();
            sb.AppendLine("--- GRIP FRAMES ---");
            sb.AppendLine(BuildGripDebug());
        }
        catch (Exception e)
        {
            sb.AppendLine("DUMP ERROR: " + e);
        }
        sb.AppendLine("===== END DUMP =====");
        EmitDebug(sb.ToString());
    }

    // false for an atom that is gone or switched off in the scene (its "On" checkbox)
    protected static bool IsAtomActive(Atom atom)
    {
        return atom != null && atom.on;
    }

    public static bool IsFemale(Atom person)
    {
        bool retVal = true;
        DAZCharacter character = person.GetComponentInChildren<DAZCharacter>();
        if (character != null)
        {
            retVal = !character.isMale;
        }
        return retVal;
    }

    private void SaveForeskinPullSetting()
    {
        try
        {
            if (!FileManagerSecure.DirectoryExists(settings_path))
            {
                FileManagerSecure.CreateDirectory(settings_path);
            }

            var newData = new JSONClass {
                { "foreskin_pullback_enabled", (_foreskinDepsMissing ? _foreskinEnabledBeforeMissing : _foreskinPullEnabledJSON.val).ToString() },
                { "foreskin_morph", _foreskinMorpheChooser != null ? _foreskinMorpheChooser.val : LoadForeskinMorphSetting() },
                { "foreskin_any_gender", _ForeskinAnyGenderEnabledJSON.val.ToString() },
                { "link_thighs_to_pelvis", _linkThighsJSON.val.ToString() },
                { "resting_pose_enabled", _restPoseEnabledJSON.val.ToString() },
            };

            FileManagerSecure.WriteAllText(settings_file, newData.ToString(""));
        }
        catch (Exception e)
        {
            SuperController.LogError($"{nameof(PoleInTheHole)}.{nameof(SaveForeskinPullSetting)}: {e}");
        }
    }

    // global foreskin morph type from config.cfg; falls back to the default when the file has no (valid) entry
    private string LoadForeskinMorphSetting()
    {
        const string defaultMorph = "HOODIE_THIN";
        try
        {
            if (FileManagerSecure.FileExists(settings_file))
            {
                JSONNode parsed = JSON.Parse(FileManagerSecure.ReadAllText(settings_file));
                JSONClass data = parsed == null ? null : parsed.AsObject;
                if (data != null && data["foreskin_morph"] != null && _foreskinMorpheChoices.Contains(data["foreskin_morph"].Value))
                {
                    return data["foreskin_morph"].Value;
                }
            }
        }
        catch (Exception e)
        {
            SuperController.LogError($"{nameof(PoleInTheHole)}.{nameof(LoadForeskinMorphSetting)}: {e}");
        }
        return defaultMorph;
    }

    // A global on/off setting from config.cfg. The file is missing, corrupt or has no such entry: the fallback (the current value).
    private bool LoadBoolSetting(string key, bool fallback)
    {
        try
        {
            if (FileManagerSecure.FileExists(settings_file))
            {
                JSONNode parsed = JSON.Parse(FileManagerSecure.ReadAllText(settings_file));
                JSONClass data = parsed == null ? null : parsed.AsObject;
                if (data != null && data[key] != null)
                {
                    return data[key].AsBool;
                }
            }
        }
        catch (Exception e)
        {
            SuperController.LogError($"{nameof(PoleInTheHole)}.{nameof(LoadBoolSetting)} ({key}): {e}");
        }
        return fallback;
    }

    private bool LoadForeskinAnyGenderSetting() { return LoadBoolSetting("foreskin_any_gender", _ForeskinAnyGenderEnabledJSON.val); }
    private bool LoadLinkThighsSetting() { return LoadBoolSetting("link_thighs_to_pelvis", _linkThighsJSON.val); }
    private bool LoadRestPoseSetting() { return LoadBoolSetting("resting_pose_enabled", _restPoseEnabledJSON.val); }
    private bool LoadForeskinPullSetting() { return LoadBoolSetting("foreskin_pullback_enabled", _foreskinPullEnabledJSON.val); }

    public override void Init()
    {
        UIDynamicTextField text = null;
        try
        {
            SuperController.LogMessage("Starting PoleInTheHole");
            SuperController.singleton.onAtomUIDsChangedHandlers += onAtomUIDsChanged;

            // tab bar: one full-width row above both columns (same approach as vam-timeline's ScreenTabs)
            // (created in InitUI: the script UI's full-width area does not exist yet during Init)
            // the full-width area does not push the columns down, so leave room for the bar at the top of both
            CreateSpacer(false).height = 65f;
            CreateSpacer(true).height = 65f;
            int leftTabStart = leftUIElements.Count;
            int rightTabStart = rightUIElements.Count;

            //TARGET CONTROLS
            _mouthEnabledJSON.storeType = JSONStorableParam.StoreType.Full;
            _mouthEnabledJSON.setCallbackFunction += (bool isChecked) => {
                if (_targetType == "Mouth" && !isChecked)
                {
                    _penisTarget = null;
                }
            };
            RegisterBool(_mouthEnabledJSON);
            CreateToggle(_mouthEnabledJSON, false);

            _chestEnabledJSON.storeType = JSONStorableParam.StoreType.Full;
            _chestEnabledJSON.setCallbackFunction += (bool isChecked) => {
                if (_targetType == "Chest" && !isChecked)
                {
                    _penisTarget = null;
                }
            };
            RegisterBool(_chestEnabledJSON);
            CreateToggle(_chestEnabledJSON, false);

            _vaginaEnabledJSON.storeType = JSONStorableParam.StoreType.Full;
            _vaginaEnabledJSON.setCallbackFunction += (bool isChecked) => {
                if (_targetType == "Vagina" && !isChecked)
                {
                    _penisTarget = null;
                }
            };
            RegisterBool(_vaginaEnabledJSON);
            CreateToggle(_vaginaEnabledJSON, false);

            _anusEnabledJSON.storeType = JSONStorableParam.StoreType.Full;
            _anusEnabledJSON.setCallbackFunction += (bool isChecked) => {
                if (_targetType == "Anus" && !isChecked)
                {
                    _penisTarget = null;
                }
            };
            RegisterBool(_anusEnabledJSON);
            CreateToggle(_anusEnabledJSON, false);

            _rHandEnabledJSON.storeType = JSONStorableParam.StoreType.Full;
            _rHandEnabledJSON.setCallbackFunction += (bool isChecked) => {
                if (_targetType == "rHand" && !isChecked)
                {
                    _penisTarget = null;
                }
            };
            RegisterBool(_rHandEnabledJSON);
            CreateToggle(_rHandEnabledJSON, false);

            _lHandEnabledJSON.storeType = JSONStorableParam.StoreType.Full;
            _lHandEnabledJSON.setCallbackFunction += (bool isChecked) => {
                if (_targetType == "lHand" && !isChecked)
                {
                    _penisTarget = null;
                }
            };
            RegisterBool(_lHandEnabledJSON);
            CreateToggle(_lHandEnabledJSON, false);

            _rFootEnabledJSON.storeType = JSONStorableParam.StoreType.Full;
            _rFootEnabledJSON.setCallbackFunction += (bool isChecked) => {
                if (_targetType == "rFoot" && !isChecked)
                {
                    _penisTarget = null;
                }
            };
            RegisterBool(_rFootEnabledJSON);
            CreateToggle(_rFootEnabledJSON, false);

            _lFootEnabledJSON.storeType = JSONStorableParam.StoreType.Full;
            _lFootEnabledJSON.setCallbackFunction += (bool isChecked) => {
                if (_targetType == "lFoot" && !isChecked)
                {
                    _penisTarget = null;
                }
            };
            RegisterBool(_lFootEnabledJSON);
            CreateToggle(_lFootEnabledJSON, false);

            //PENIS CONTROLS
            // global preference: read from config.cfg and deliberately not registered, so scene/preset loads cannot override it
            _foreskinPullEnabledJSON.val = LoadForeskinPullSetting();
            _foreskinPullEnabledJSON.setCallbackFunction += (bool isChecked) => {
                SaveForeskinPullSetting();
                cleanup();
                SetForeskinUIVisible(isChecked);
            };
            _foreskinPullToggle = CreateToggle(_foreskinPullEnabledJSON, false);
            text =CreateTextField(new JSONStorableString("text",
                "<b>Global setting:</b> \"Foreskin Enabled and Pullback\" is saved to a shared config file, not to the scene, " +
                "so it is read by every instance of PoleInTheHole. Changing it here changes it for all of them."
                ), false);
            text.height = 140f;
            // warning shown only while the morph packages are missing (see get_morphs)
            UIDynamicTextField missingField = CreateTextField(_foreskinMissingJSON, false);
            missingField.height = 560f;
            HideUIWhen(missingField, () => _foreskinDepsMissing);
            int foreskinFixedStart = leftUIElements.Count - 3; // the enable toggle, its note and the missing-packages warning, always shown on the Foreskin tab
            int foreskinUIStart = leftUIElements.Count; // everything created from here to the last foreskin slider is hidden when foreskin is off

            // global preference like the enable toggle: read from config.cfg and deliberately not registered, so scene/preset loads cannot override it
            _ForeskinAnyGenderEnabledJSON.valNoCallback = LoadForeskinAnyGenderSetting();
            _ForeskinAnyGenderEnabledJSON.setCallbackFunction += (bool isChecked) => {
                SaveForeskinPullSetting();
                syncOtherPersonAtoms();
                cleanup();
            };
            CreateToggle(_ForeskinAnyGenderEnabledJSON, false);

            _foreskinMorpheChoices.Add("HOODIE");
            _foreskinMorpheChoices.Add("HOODIE_THIN");
            _foreskinMorpheChoices.Add("PBMFS02");
            _foreskinMorpheChoices.Add("PBMFS03");
            _foreskinMorpheChoices.Add("PBMFS04");
            _foreskinMorpheChoices.Add("PBMFS05");
            _foreskinMorpheChoices.Add(CustomMorphChoice);
            _foreskinMorpheChooser = new JSONStorableStringChooser("Foreskin Morphes", _foreskinMorpheChoices, "HOODIE_THIN", "Foreskin Morphe", (string choice) => {
                SaveForeskinPullSetting();
                // leaving "Custom Morph" puts the picked morph back to rest
                if (choice != CustomMorphChoice) ReleaseCustomMorph();
                SetForeskinUIVisible(_foreskinPullEnabledJSON.val);
            });
            // global preference like the enable toggle: read from config.cfg and deliberately not registered, so scene/preset loads cannot override it
            _foreskinMorpheChooser.valNoCallback = LoadForeskinMorphSetting();
            UIDynamicPopup _foreskinMorphePopup = CreatePopup(_foreskinMorpheChooser, false);

            // "Custom Morph" picker and amount, right below the morph selector; only shown while "Custom Morph" is selected
            int customUIStart = leftUIElements.Count;
            RegisterStringChooser(_foreskinCustomMorphChooser);
            _foreskinCustomMorphChooser.setCallbackFunction += (string choice) => ReleaseCustomMorph();
            CreateFilterablePopup(_foreskinCustomMorphChooser);
            _foreskinCustomAmountJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_foreskinCustomAmountJSON);
            CreateSlider(_foreskinCustomAmountJSON, false);
            int customUIEnd = leftUIElements.Count;

            _foreskinPullHandFromBaseOffsetJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_foreskinPullHandFromBaseOffsetJSON);
            HideUIWhen(CreateSlider(_foreskinPullHandFromBaseOffsetJSON, false), () => _rHandEnabledJSON.val || _lHandEnabledJSON.val || _rFootEnabledJSON.val || _lFootEnabledJSON.val || (_customTargetChooser != null && _customTargetChooser.val != "None"));

            _foreskinPullVagAnusFromBaseOffsetJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_foreskinPullVagAnusFromBaseOffsetJSON);
            HideUIWhen(CreateSlider(_foreskinPullVagAnusFromBaseOffsetJSON, false), () => _vaginaEnabledJSON.val || _anusEnabledJSON.val);

            _foreskinPullMouthFromBaseOffsetJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_foreskinPullMouthFromBaseOffsetJSON);
            HideUIWhen(CreateSlider(_foreskinPullMouthFromBaseOffsetJSON, false), () => _mouthEnabledJSON.val);

            _foreskinPullChestFromBaseOffsetJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_foreskinPullChestFromBaseOffsetJSON);
            HideUIWhen(CreateSlider(_foreskinPullChestFromBaseOffsetJSON, false), () => _chestEnabledJSON.val);

            _foreskinPullMinAmountJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_foreskinPullMinAmountJSON);
            CreateSlider(_foreskinPullMinAmountJSON, false);

            _foreskinPullMaxAmountJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_foreskinPullMaxAmountJSON);
            CreateSlider(_foreskinPullMaxAmountJSON, false);

            _morphSpeedJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_morphSpeedJSON);
            CreateSlider(_morphSpeedJSON, false);

            CreateSpacer(false).height = 20f;
            int hoodieUIStart = leftUIElements.Count;

            Hoodie_AmountJson.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(Hoodie_AmountJson);
            CreateSlider(Hoodie_AmountJson, false);

            Hoodie_Fold_Rem_and_jar_Base_AmountJson.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(Hoodie_Fold_Rem_and_jar_Base_AmountJson);
            CreateSlider(Hoodie_Fold_Rem_and_jar_Base_AmountJson, false);

            Hoodie_Retracted_AmountJson.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(Hoodie_Retracted_AmountJson);
            CreateSlider(Hoodie_Retracted_AmountJson, false);

            Hoodie_Retracted_More_AmountJson.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(Hoodie_Retracted_More_AmountJson);
            CreateSlider(Hoodie_Retracted_More_AmountJson, false);

            Hoodie_Retracted_delay_AmountJson.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(Hoodie_Retracted_delay_AmountJson);
            CreateSlider(Hoodie_Retracted_delay_AmountJson, false);
            int skinUIStart = leftUIElements.Count;

            CreateSpacer(false).height = 20f;

            _Penis_Skin3AmountJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_Penis_Skin3AmountJSON);
            CreateSlider(_Penis_Skin3AmountJSON, false);

            Frsk_Scale_Point_AmountJson.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(Frsk_Scale_Point_AmountJson);
            CreateSlider(Frsk_Scale_Point_AmountJson, false);

            Frsk_Globe_AmountJson.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(Frsk_Globe_AmountJson);
            CreateSlider(Frsk_Globe_AmountJson, false);

            GI_big_AmountJson.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(GI_big_AmountJson);
            CreateSlider(GI_big_AmountJson, false);

            GI_small_AmountJson.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(GI_small_AmountJson);
            CreateSlider(GI_small_AmountJson, false);

            PBMFS01_AmountJson.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(PBMFS01_AmountJson);
            CreateSlider(PBMFS01_AmountJson, false);

            _foreskinUIElements.Clear();
            _foreskinHoodieUIElements.Clear();
            _foreskinSkinUIElements.Clear();
            _foreskinCustomUIElements.Clear();
            for (int i = foreskinUIStart; i < leftUIElements.Count; i++)
            {
                if (i >= customUIStart && i < customUIEnd) _foreskinCustomUIElements.Add(leftUIElements[i]);
                else if (i >= skinUIStart) _foreskinSkinUIElements.Add(leftUIElements[i]);
                else if (i >= hoodieUIStart) _foreskinHoodieUIElements.Add(leftUIElements[i]);
                else _foreskinUIElements.Add(leftUIElements[i]);
            }
            int foreskinEnd = leftUIElements.Count; // the left column from foreskinFixedStart to here belongs to the Foreskin tab

            //TARGET GENDER CONTROLS
            _femaleEnabledJSON.storeType = JSONStorableParam.StoreType.Full;
            _femaleEnabledJSON.setCallbackFunction += (bool isChecked) => syncOtherPersonAtoms();
            RegisterBool(_femaleEnabledJSON);
            CreateToggle(_femaleEnabledJSON, false);

            _maleEnabledJSON.storeType = JSONStorableParam.StoreType.Full;
            _maleEnabledJSON.setCallbackFunction += (bool isChecked) => syncOtherPersonAtoms();
            RegisterBool(_maleEnabledJSON);
            CreateToggle(_maleEnabledJSON, false);

            _customTargetAtomChooser = new JSONStorableStringChooser("customTargetAtom",
                getCustomTargetAtomChoices(), "None", "Custom Target Atom", (string name) => {
                    _customTargetChooser.SetVal("None");
                    syncCustomTarget();
                });
            RegisterStringChooser(_customTargetAtomChooser);
            _customTargetAtomPopup = CreateFilterablePopup(_customTargetAtomChooser);
            _customTargetAtomPopup.popup.onOpenPopupHandlers += () =>
            {
                _customTargetAtomChooser.choices = getCustomTargetAtomChoices();
            };

            _customTargetChooser = new JSONStorableStringChooser("customTarget",
                getCustomTargetChoices(), "None", "Custom Target", (string name) => syncCustomTarget());
            RegisterStringChooser(_customTargetChooser);
            _customTargetPopup = CreateFilterablePopup(_customTargetChooser);
            _customTargetPopup.popup.onOpenPopupHandlers += () =>
            {
                _customTargetChooser.choices = getCustomTargetChoices();
            };

            // preview toggles

            _penisRadiusAmountJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_penisRadiusAmountJSON);
            CreateSlider(_penisRadiusAmountJSON, false);

            _penisHeightAmountJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_penisHeightAmountJSON);
            CreateSlider(_penisHeightAmountJSON, false);
            _penisBehindAmountJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_penisBehindAmountJSON);
            CreateSlider(_penisBehindAmountJSON, false);

            _foreskinRadiusAmountJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_foreskinRadiusAmountJSON);
            _foreskinRadiusSlider = CreateSlider(_foreskinRadiusAmountJSON, true);
            _foreskinRadiusSlider.gameObject.SetActive(_foreskinPullEnabledJSON.val);

            CreateSpacer(false).height = 70f;

            _minTargetDistanceJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_minTargetDistanceJSON);
            CreateSlider(_minTargetDistanceJSON, false);

            _minRetargetDistanceJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_minRetargetDistanceJSON);
            CreateSlider(_minRetargetDistanceJSON, false);

            CreateSpacer(false).height = 20f;

            _relaxWhenInsideJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterBool(_relaxWhenInsideJSON);
            CreateToggle(_relaxWhenInsideJSON, false);
            _insideRadiusJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_insideRadiusJSON);
            CreateSlider(_insideRadiusJSON, false);
            CreateSpacer(false).height = 20f;

            _baseAlignMaxJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_baseAlignMaxJSON);
            HideUIWhen(CreateSlider(_baseAlignMaxJSON, false), () => _chestEnabledJSON.val || _vaginaEnabledJSON.val || _anusEnabledJSON.val);
            _baseAlignMaxHandFootCustomJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_baseAlignMaxHandFootCustomJSON);
            HideUIWhen(CreateSlider(_baseAlignMaxHandFootCustomJSON, false), () => _rHandEnabledJSON.val || _lHandEnabledJSON.val || _rFootEnabledJSON.val || _lFootEnabledJSON.val || (_customTargetChooser != null && _customTargetChooser.val != "None"));
            _baseAlignMaxMouthJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_baseAlignMaxMouthJSON);
            HideUIWhen(CreateSlider(_baseAlignMaxMouthJSON, false), () => _mouthEnabledJSON.val);
            _baseAlignSpeedJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_baseAlignSpeedJSON);
            CreateSlider(_baseAlignSpeedJSON, false);
            _baseRestCapJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_baseRestCapJSON);
            CreateSlider(_baseRestCapJSON, false);
            CreateSpacer(false).height = 20f;

            _vaginaRaiseEnabledJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterBool(_vaginaRaiseEnabledJSON);
            HideUIWhen(CreateToggle(_vaginaRaiseEnabledJSON, false), () => _vaginaEnabledJSON.val);
            _vaginaRaiseJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_vaginaRaiseJSON);
            HideUIWhen(CreateSlider(_vaginaRaiseJSON, false), () => _vaginaEnabledJSON.val && _vaginaRaiseEnabledJSON.val);

            CreateSpacer(false).height = 20f;

            _tipForceJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_tipForceJSON);
            CreateSlider(_tipForceJSON, false);

            text = CreateTextField(new JSONStorableString("text",
                "<b>(Experimental)</b> An additional continuous force and torque on the penis tip towards the target. " +
                "Can help sliding it in at particular steep angles."
                ), false);
            text.height = 120f;

            CreateSpacer(false).height = 20f;

            // RIGHT COLUMN of the Target tab: base position/rotation control, thigh link, rest pose, target curve, adaptation, pop out
            _penisBasePositionControlJSON = new JSONStorableBool("Penis Base Position Control", true);
            _penisBasePositionControlJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterBool(_penisBasePositionControlJSON);
            CreateToggle(_penisBasePositionControlJSON, true);

            _penisBaseRotationControlJSON = new JSONStorableBool("Penis Base Rotation Control", true);
            _penisBaseRotationControlJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterBool(_penisBaseRotationControlJSON);
            CreateToggle(_penisBaseRotationControlJSON, true);

            CreateSpacer(true).height = 20f;

            // global preference: read from config.cfg and deliberately not registered, so scene/preset loads cannot override it
            _linkThighsJSON.valNoCallback = LoadLinkThighsSetting();
            _linkThighsJSON.setCallbackFunction += (bool isChecked) => {
                SaveForeskinPullSetting();
                if (!isSceneLoaded) return;
                if (isChecked) LinkThighControlsToBody();
                else UnlinkThighControlsFromBody();
            };
            CreateToggle(_linkThighsJSON, true);

            CreateSpacer(true).height = 20f;

            _maxPenisAngleJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_maxPenisAngleJSON);
            CreateSlider(_maxPenisAngleJSON, true);
            _maxPenisAngleOrificeJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_maxPenisAngleOrificeJSON);
            CreateSlider(_maxPenisAngleOrificeJSON, true);

            CreateSpacer(true).height = 20f;

            // global preference: read from config.cfg and deliberately not registered, so scene/preset loads cannot override it
            _restPoseEnabledJSON.valNoCallback = LoadRestPoseSetting();
            _restPoseEnabledJSON.setCallbackFunction += (bool isChecked) => SaveForeskinPullSetting();
            CreateToggle(_restPoseEnabledJSON, true);
            _handRestEnabledJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterBool(_handRestEnabledJSON);
            HideUIWhen(CreateToggle(_handRestEnabledJSON, true), () => _restPoseEnabledJSON.val).label = "Ease Into Rest Pose Near Base (Hands/Feet)";
            _restAngleFromChestJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_restAngleFromChestJSON);
            HideUIWhen(CreateSlider(_restAngleFromChestJSON, true), () => _restPoseEnabledJSON.val);
            _restBendAngleJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_restBendAngleJSON);
            HideUIWhen(CreateSlider(_restBendAngleJSON, true), () => _restPoseEnabledJSON.val);
            _transitionTimeJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_transitionTimeJSON);
            CreateSlider(_transitionTimeJSON, true);
            _handRestDistanceJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_handRestDistanceJSON);
            HideUIWhen(CreateSlider(_handRestDistanceJSON, true), () => _restPoseEnabledJSON.val && _handRestEnabledJSON.val);
            _handRestEaseInJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_handRestEaseInJSON);
            HideUIWhen(CreateSlider(_handRestEaseInJSON, true), () => _restPoseEnabledJSON.val && _handRestEnabledJSON.val);

            _handRestEaseMinJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_handRestEaseMinJSON);
            HideUIWhen(CreateSlider(_handRestEaseMinJSON, true), () => _restPoseEnabledJSON.val && _handRestEnabledJSON.val);

            CreateSpacer(true).height = 20f;

            _targetBendJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_targetBendJSON);
            CreateSlider(_targetBendJSON, true);
            _extendCurveJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterBool(_extendCurveJSON);
            CreateToggle(_extendCurveJSON, true);
            _curveExtensionJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_curveExtensionJSON);
            HideUIWhen(CreateSlider(_curveExtensionJSON, true), () => _extendCurveJSON.val);

            CreateSpacer(true).height = 20f;

            _adaptationRateJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_adaptationRateJSON);
            CreateSlider(_adaptationRateJSON, true);

            // read-only: shows the rate actually being applied right now (switches to 100 when inside).
            // Not registered, so it is never saved with the scene.
            UIDynamicSlider effectiveRateSlider = CreateSlider(_effectiveRateJSON, true);
            effectiveRateSlider.slider.interactable = false;

            _dynamicAdaptionRateJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterBool(_dynamicAdaptionRateJSON);
            CreateToggle(_dynamicAdaptionRateJSON, true);

            _fullRateWithTargetJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterBool(_fullRateWithTargetJSON);
            CreateToggle(_fullRateWithTargetJSON, true);

            text = CreateTextField(new JSONStorableString("text",
                "Percentage of adaptation per second (100 = instant). " +
                "If dynamic adaptation rate is on, the effective rate will be 0 " +
                "at \"Min Target Distance\", and reach the given value at " +
                "\"Min Retarget Distance\". " +
                "With \"Full Adaptation Rate When Inside\" on, the rate is 100 as soon as the tip is past the target point or within the inside radius; " +
                "otherwise the slider applies."
                ), true);
            text.height = 270f;

            CreateSpacer(true).height = 20f;

            _avoidPopOutJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterBool(_avoidPopOutJSON);
            CreateToggle(_avoidPopOutJSON, true);

            _popOutInsideTimeJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_popOutInsideTimeJSON);
            HideUIWhen(CreateSlider(_popOutInsideTimeJSON, true), () => _avoidPopOutJSON.val);

            _popOutOutsideTimeJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_popOutOutsideTimeJSON);
            HideUIWhen(CreateSlider(_popOutOutsideTimeJSON, true), () => _avoidPopOutJSON.val);

            text = CreateTextField(new JSONStorableString("text",
                "Active penis pop out prevention. " +
                "Pop out detection only starts once the penis has been inside the target (the state \"Show Inside State\" shows) for \"Inside Time\". " +
                "If it is then outside for \"Outside Time\" in a row, penis collision is disabled and the adaptation rate is set to 100 so it snaps straight back in. " +
                "That is held for 0.3s so collisions stay off and it can slide back in."
                ), true);
            text.height = 310f;

            _tipCylEnabledJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterBool(_tipCylEnabledJSON);
            CreateToggle(_tipCylEnabledJSON, true);
            _tipCylBottomJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_tipCylBottomJSON);
            HideUIWhen(CreateSlider(_tipCylBottomJSON, true), () => _tipCylEnabledJSON.val);
            _tipCylTopJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_tipCylTopJSON);
            HideUIWhen(CreateSlider(_tipCylTopJSON, true), () => _tipCylEnabledJSON.val);
            text = CreateTextField(new JSONStorableString("text",
                "Vagina and anus only. A cylinder is projected from the entrance up into the body along the entry axis (the \"Show Target\" cylinder). " +
                "It is \"Bottom Radius\" wide at the entrance and \"Top Radius\" wide at its far end, and as long as the penis. " +
                "While the middle of the penis is inside it but the tip is outside it (the penis has folded and the tip has slipped out), " +
                "penis collision is turned off and the adaptation rate is set to 100 so the tip can swing back in; collision comes back on as soon as the tip is inside the cylinder again, " +
                "or after 1.5s if it cannot get there. \"Show Inside State\" (Settings tab) draws the cylinder, and turns it and the tip marker red while this is happening."
                ), true);
            text.height = 330f;

            // what each target type toggle governs, see HideUIWhen
            System.Func<bool> mouthUsed = () => _mouthEnabledJSON.val;
            System.Func<bool> chestUsed = () => _chestEnabledJSON.val;
            System.Func<bool> vaginaUsed = () => _vaginaEnabledJSON.val;
            System.Func<bool> anusUsed = () => _anusEnabledJSON.val;
            System.Func<bool> handUsed = () => _rHandEnabledJSON.val || _lHandEnabledJSON.val;
            System.Func<bool> footUsed = () => _rFootEnabledJSON.val || _lFootEnabledJSON.val;

            _mouthOffsetXJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_mouthOffsetXJSON);
            HideUIWhen(CreateSlider(_mouthOffsetXJSON, false), mouthUsed).label = _mouthOffsetXJSON.name + " (right of target)";
            _mouthOffsetYJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_mouthOffsetYJSON);
            HideUIWhen(CreateSlider(_mouthOffsetYJSON, false), mouthUsed).label = _mouthOffsetYJSON.name + " (up to nose)";
            _mouthOffsetZJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_mouthOffsetZJSON);
            HideUIWhen(CreateSlider(_mouthOffsetZJSON, false), mouthUsed).label = _mouthOffsetZJSON.name + " (out of mouth)";

            HideUIWhen(CreateSpacer(false), mouthUsed).height = 20f;

            _chestOffsetXJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_chestOffsetXJSON);
            HideUIWhen(CreateSlider(_chestOffsetXJSON, false), chestUsed).label = _chestOffsetXJSON.name + " (right of target)";
            _chestOffsetYJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_chestOffsetYJSON);
            HideUIWhen(CreateSlider(_chestOffsetYJSON, false), chestUsed).label = _chestOffsetYJSON.name + " (up to nose)";
            _chestOffsetZJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_chestOffsetZJSON);
            HideUIWhen(CreateSlider(_chestOffsetZJSON, false), chestUsed).label = _chestOffsetZJSON.name + " (to/from chest)";

            HideUIWhen(CreateSpacer(false), chestUsed).height = 20f;

            _vaginaOffsetXJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_vaginaOffsetXJSON);
            HideUIWhen(CreateSlider(_vaginaOffsetXJSON, false), vaginaUsed).label = _vaginaOffsetXJSON.name + " (right of target)";
            _vaginaOffsetYJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_vaginaOffsetYJSON);
            HideUIWhen(CreateSlider(_vaginaOffsetYJSON, false), vaginaUsed).label = _vaginaOffsetYJSON.name + " (up into vagina)";
            _vaginaOffsetZJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_vaginaOffsetZJSON);
            HideUIWhen(CreateSlider(_vaginaOffsetZJSON, false), vaginaUsed).label = _vaginaOffsetZJSON.name + " (forward to belly)";

            HideUIWhen(CreateSpacer(false), vaginaUsed).height = 20f;

            _anusOffsetXJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_anusOffsetXJSON);
            HideUIWhen(CreateSlider(_anusOffsetXJSON, false), anusUsed).label = _anusOffsetXJSON.name + " (right of target)";
            _anusOffsetYJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_anusOffsetYJSON);
            HideUIWhen(CreateSlider(_anusOffsetYJSON, false), anusUsed).label = _anusOffsetYJSON.name + " (up into vagina)";
            _anusOffsetZJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_anusOffsetZJSON);
            HideUIWhen(CreateSlider(_anusOffsetZJSON, false), anusUsed).label = _anusOffsetZJSON.name + " (forward to belly)";

            HideUIWhen(CreateSpacer(false), anusUsed).height = 20f;

            // automatic hand / foot target point measured from each model's own fingers / toes. While it is on, the grip sliders
            // (fractions of the measured hand / foot size, so they suit every model) set the point; while it is off, the manual
            // cm sliders do. "Learn" turns the manual sliders into grip fractions. Switching refreshes the visible controls.
            _autoGripOffsetJSON.storeType = JSONStorableParam.StoreType.Full;
            _autoGripOffsetJSON.setCallbackFunction += (bool isChecked) => SetTab(_activeTab);
            RegisterBool(_autoGripOffsetJSON);
            System.Func<bool> handOrFootUsed = () => handUsed() || footUsed();
            System.Func<bool> handAuto = () => handUsed() && _autoGripOffsetJSON.val;
            System.Func<bool> footAuto = () => footUsed() && _autoGripOffsetJSON.val;
            System.Func<bool> handManual = () => handUsed() && !_autoGripOffsetJSON.val;
            System.Func<bool> footManual = () => footUsed() && !_autoGripOffsetJSON.val;
            HideUIWhen(CreateToggle(_autoGripOffsetJSON, false), handOrFootUsed);

            _handGripAlongJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_handGripAlongJSON);
            HideUIWhen(CreateSlider(_handGripAlongJSON, false), handAuto).label = "Hand Grip Along (x hand length, + to fingers)";
            _handGripAcrossJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_handGripAcrossJSON);
            HideUIWhen(CreateSlider(_handGripAcrossJSON, false), handAuto).label = "Hand Grip Across (x hand width, + to thumb)";
            _handGripDepthJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_handGripDepthJSON);
            HideUIWhen(CreateSlider(_handGripDepthJSON, false), handAuto).label = "Hand Grip Depth (x hand width, + into palm)";

            UIDynamicButton learnHandButton = CreateButton("Learn Auto Hand Offset From Sliders", false);
            learnHandButton.button.onClick.AddListener(() => LearnGripFromSliders(false));
            HideUIWhen(learnHandButton, handManual);

            _handOffsetXJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_handOffsetXJSON);
            HideUIWhen(CreateSlider(_handOffsetXJSON, false), handManual).label = _handOffsetXJSON.name + " (to fingers)";
            _handOffsetYJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_handOffsetYJSON);
            HideUIWhen(CreateSlider(_handOffsetYJSON, false), handManual).label = _handOffsetYJSON.name + " (to back of hand)";
            _handOffsetZJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_handOffsetZJSON);
            HideUIWhen(CreateSlider(_handOffsetZJSON, false), handManual).label = _handOffsetZJSON.name + " (to thumb)";

            // rotation of the hand's entry axis, shown whether the offset is automatic or manual; "Show Target" draws the result.
            // With Auto Hand Rotation on the axis follows the line through the knuckle joints and the sliders only trim it.
            _autoHandRotationJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterBool(_autoHandRotationJSON);
            HideUIWhen(CreateToggle(_autoHandRotationJSON, false), handUsed);
            _handRotationXJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_handRotationXJSON);
            HideUIWhen(CreateSlider(_handRotationXJSON, false), handUsed).label = _handRotationXJSON.name + " (about the fingers axis, trim when auto)";
            _handRotationYJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_handRotationYJSON);
            HideUIWhen(CreateSlider(_handRotationYJSON, false), handUsed).label = _handRotationYJSON.name + " (about the back of hand axis, trim when auto)";

            HideUIWhen(CreateSpacer(false), handUsed).height = 20f;

            _VRhandOffsetXJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_VRhandOffsetXJSON);
            CreateSlider(_VRhandOffsetXJSON, false).label = _VRhandOffsetXJSON.name + " (to fingers)";
            _VRhandOffsetYJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_VRhandOffsetYJSON);
            CreateSlider(_VRhandOffsetYJSON, false).label = _VRhandOffsetYJSON.name + " (to back of hand)";
            _VRhandOffsetZJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_VRhandOffsetZJSON);
            CreateSlider(_VRhandOffsetZJSON, false).label = _VRhandOffsetZJSON.name + " (to thumb)";

            CreateSpacer(false).height = 20f;

            _footFacePenisJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterBool(_footFacePenisJSON);
            HideUIWhen(CreateToggle(_footFacePenisJSON, false), footAuto);
            _footGripAlongJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_footGripAlongJSON);
            HideUIWhen(CreateSlider(_footGripAlongJSON, false), footAuto).label = "Foot Grip Along (x foot length, + to toes)";
            _footGripAcrossJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_footGripAcrossJSON);
            HideUIWhen(CreateSlider(_footGripAcrossJSON, false), footAuto).label = "Foot Grip Across (x foot width, + to big toe)";
            _footGripDepthJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_footGripDepthJSON);
            HideUIWhen(CreateSlider(_footGripDepthJSON, false), footAuto).label = "Foot Grip Depth (x foot width, + into sole)";

            UIDynamicButton learnFootButton = CreateButton("Learn Auto Foot Offset From Sliders", false);
            learnFootButton.button.onClick.AddListener(() => LearnGripFromSliders(true));
            HideUIWhen(learnFootButton, footManual);

            _footOffsetXJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_footOffsetXJSON);
            HideUIWhen(CreateSlider(_footOffsetXJSON, false), footManual).label = _footOffsetXJSON.name + " (to knee)";
            _footOffsetYJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_footOffsetYJSON);
            HideUIWhen(CreateSlider(_footOffsetYJSON, false), footManual).label = _footOffsetYJSON.name + " (to back of foot)";
            _footOffsetZJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_footOffsetZJSON);
            HideUIWhen(CreateSlider(_footOffsetZJSON, false), footManual).label = _footOffsetZJSON.name + " (to toes)";

            HideUIWhen(CreateSpacer(false), footUsed).height = 20f;

            _customTargetOffsetXJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_customTargetOffsetXJSON);
            CreateSlider(_customTargetOffsetXJSON, false).label = _customTargetOffsetXJSON.name + " (custom local x)";
            _customTargetOffsetYJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_customTargetOffsetYJSON);
            CreateSlider(_customTargetOffsetYJSON, false).label = _customTargetOffsetYJSON.name + " (custom local y)";
            _customTargetOffsetZJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterFloat(_customTargetOffsetZJSON);
            CreateSlider(_customTargetOffsetZJSON, false).label = _customTargetOffsetZJSON.name + " (custom local z)";

            // everything from here to the end of the left column (the show toggles and the printout) belongs to the Debug tab
            int debugUIStart = leftUIElements.Count;

            // presets at the top of the tab: everything registered except the global settings stored in config.cfg
            UIDynamicButton savePresetButton = CreateButton("Save Preset...", false);
            savePresetButton.button.onClick.AddListener(SavePresetDialog);
            UIDynamicButton loadPresetButton = CreateButton("Load Preset...", false);
            loadPresetButton.button.onClick.AddListener(LoadPresetDialog);
            UIDynamicButton resetButton = CreateButton("Reset To Defaults", false);
            resetButton.button.onClick.AddListener(ResetToDefaults);
            CreateSpacer(false).height = 20f;

            _showTargetJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterBool(_showTargetJSON);
            CreateToggle(_showTargetJSON, false);
            _showSearchAreaJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterBool(_showSearchAreaJSON);
            CreateToggle(_showSearchAreaJSON, false);
            _showAllTargetsJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterBool(_showAllTargetsJSON);
            CreateToggle(_showAllTargetsJSON, false);
            _showInsideJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterBool(_showInsideJSON);
            CreateToggle(_showInsideJSON, false);
            _showCurveJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterBool(_showCurveJSON);
            CreateToggle(_showCurveJSON, false);

            UIDynamicButton logGripButton = CreateButton("Log Hand/Foot Auto Offsets", false);
            logGripButton.button.onClick.AddListener(LogGripFrames);
            UIDynamicButton dumpAllButton = CreateButton("Dump All Debug Info (log + clipboard)", false);
            dumpAllButton.button.onClick.AddListener(DumpAllDebug);

            // live printout of what is being targeted, on while the Debug tab is open; the text is never registered, so it is not saved with the scene
            _debugTextField = CreateTextField(_debugTextJSON, true);
            _debugTextField.height = 900f; // tall enough for the longest printout (about 25 lines, some wrapping)
            _debugTextField.gameObject.SetActive(false);

            // sort everything created after the tab buttons into its tab. The foreskin sliders that depend on the toggle and
            // morph type live in the _foreskin*UIElements lists, and the foreskin react radius slider has its own handling,
            // so they are left out here; SetTab combines them with the active tab.
            _tabTargetElements.Clear();
            _tabForeskinElements.Clear();
            _tabDebugElements.Clear();
            for (int i = leftTabStart; i < leftUIElements.Count; i++)
            {
                if (i >= debugUIStart)
                {
                    // the printout text is shown by SetTab only while its tick box is on
                    if (_debugTextField == null || leftUIElements[i] != _debugTextField.transform) _tabDebugElements.Add(leftUIElements[i]);
                }
                else if (i >= foreskinFixedStart && i < foreskinUIStart) _tabForeskinElements.Add(leftUIElements[i]); // enable toggle + note
                else if (i >= foreskinUIStart && i < foreskinEnd) continue; // handled by the _foreskin*UIElements lists
                else _tabTargetElements.Add(leftUIElements[i]);
            }
            for (int i = rightTabStart; i < rightUIElements.Count; i++)
            {
                if (_foreskinRadiusSlider != null && rightUIElements[i] == _foreskinRadiusSlider.transform) continue;
                if (_debugTextField != null && rightUIElements[i] == _debugTextField.transform) continue; // shown by SetTab on the Debug tab
                _tabTargetElements.Add(rightUIElements[i]);
            }
            // refresh the hidden controls whenever a toggle (or the custom target) that governs one changes
            foreach (JSONStorableBool governing in new JSONStorableBool[] { _extendCurveJSON, _vaginaRaiseEnabledJSON, _avoidPopOutJSON, _tipCylEnabledJSON, _restPoseEnabledJSON, _handRestEnabledJSON,
                _mouthEnabledJSON, _chestEnabledJSON, _vaginaEnabledJSON, _anusEnabledJSON, _rHandEnabledJSON, _lHandEnabledJSON, _rFootEnabledJSON, _lFootEnabledJSON })
            {
                governing.setCallbackFunction += (bool isChecked) => SetTab(_activeTab);
            }
            _customTargetChooser.setCallbackFunction += (string choice) => SetTab(_activeTab);
            SetTab(TabTarget);

            _penisTarget = null;
            _targetOffset = new Vector3(0f, 0f, 0f);

            _pelvis = containingAtom.rigidbodies.First(rb => rb.name == "pelvis");
            _chest = containingAtom.rigidbodies.FirstOrDefault(rb => rb.name == "chest");
            _penisBase = containingAtom.freeControllers.First(fc => fc.name == "penisBaseControl");
            _penisMid = containingAtom.freeControllers.First(fc => fc.name == "penisMidControl");
            _penisTip = containingAtom.freeControllers.First(fc => fc.name == "penisTipControl");

            _penisMid.currentPositionState = FreeControllerV3.PositionState.Off;
            _penisTip.currentPositionState = FreeControllerV3.PositionState.Off;
            _gen1 = containingAtom.rigidbodies.First(rb => rb.name == "Gen1");
            _gen2 = containingAtom.rigidbodies.First(rb => rb.name == "Gen2");
            _gen3 = containingAtom.rigidbodies.First(rb => rb.name == "Gen3");

            StartCoroutine(WaitForLoadingComplete());
        }
        catch (Exception e)
        {
            SuperController.LogError($"{nameof(PoleInTheHole)}.{nameof(Init)}: {e}");
        }
    }

    // looks a morph up in a var package without caring which version is installed (the uid has the version in it)
    private DAZMorph FindPackageMorph(string package, string path)
    {
        for (int v = 40; v >= 1; v--)
        {
            DAZMorph morph = Selector.morphsControlMaleUI.GetMorphByUid(package + "." + v + ":" + path);
            if (morph != null) return morph;
        }
        return null;
    }

    protected bool _foreskinDepsMissing = false;
    protected bool _foreskinEnabledBeforeMissing = false;
    protected UIDynamicToggle _foreskinPullToggle;
    protected JSONStorableString _foreskinMissingJSON = new JSONStorableString("foreskinMissingMessage", "");

    protected void SetForeskinDepsMissing(bool missing, string message)
    {
        _foreskinMissingJSON.val = message;
        if (_foreskinDepsMissing == missing) return;
        _foreskinDepsMissing = missing;
        // the toggle is forced off and greyed out while the packages are missing; the saved global setting is left untouched
        if (missing)
        {
            _foreskinEnabledBeforeMissing = _foreskinPullEnabledJSON.val;
            _foreskinPullEnabledJSON.valNoCallback = false;
        }
        else
        {
            _foreskinPullEnabledJSON.valNoCallback = _foreskinEnabledBeforeMissing;
        }
        if (_foreskinPullToggle != null && _foreskinPullToggle.toggle != null) _foreskinPullToggle.toggle.interactable = !missing;
        if (_foreskinMorpheChooser != null && _foreskinPullEnabledJSON != null)
        {
            SetTab(_activeTab); // shows or hides the message and the foreskin controls
        }
    }

    private void get_morphs()
    {
        if(isSceneLoaded && _penisBase != null && _penisBasePositionControlJSON != null && _foreskinMorpheChooser != null && _ForeskinAnyGenderEnabledJSON != null && containingAtom != null)
        {
            morphs_got=false;
            Selector = containingAtom.GetComponentInChildren<DAZCharacterSelector>();

            if (Selector != null && Selector.morphsControlMaleUI != null && (Selector.gender == DAZCharacterSelector.Gender.Male || _ForeskinAnyGenderEnabledJSON.val))
            {
                {
                    Frsk_Scale_Point = Selector.morphsControlMaleUI.GetMorphByUid("Frsk_Scale_Point");
                    Frsk_Globe = Selector.morphsControlMaleUI.GetMorphByUid("Frsk_Globe");
                    GI_big = Selector.morphsControlMaleUI.GetMorphByUid("Gl_Big");
                    GI_small = Selector.morphsControlMaleUI.GetMorphByUid("Gl_Small");
                    Penis_Skin3 = FindPackageMorph("VamTastic.Penis_Skin_morphs", "/Custom/Atom/Person/Morphs/male_genitalia/VamTastic/Penis_Skin3.vmi");
                    PBMFS01 = Selector.morphsControlMaleUI.GetMorphByUid("PBMFS01");
                    _alternateMorphNames.Clear();
                    _alternateMorphs.Clear();
                    foreach (string choice in _foreskinMorpheChoices)
                    {
                        if (choice == "HOODIE" || choice == "HOODIE_THIN" || choice == CustomMorphChoice) continue;
                        DAZMorph alt = Selector.morphsControlMaleUI.GetMorphByUid(choice);
                        if (alt != null)
                        {
                            _alternateMorphNames.Add(choice);
                            _alternateMorphs.Add(alt);
                        }
                    }
                    // every morph of the character is offered for "Custom Morph"
                    List<string> allMorphNames = Selector.morphsControlMaleUI.GetMorphDisplayNames();
                    if (allMorphNames != null) _foreskinCustomMorphChooser.choices = allMorphNames;
                    ReleaseCustomMorph();
                    const string hoodiePkg = "Jackaroo.Hoodie_Retracted_More";
                    const string morphDir = "/Custom/Atom/Person/Morphs/male_genitalia/";
                    Hoodie = FindPackageMorph(hoodiePkg, morphDir + "Hoodie.vmi");
                    Hoodie_thin = FindPackageMorph(hoodiePkg, morphDir + "Hoodie_Shaftonly_Thinner.vmi");
                    Hoodie_Fold_Rem_Base = FindPackageMorph(hoodiePkg, morphDir + "Hoodie_Fold_Remove.vmi");
                    Hoodie_Fold_Rem_JaR = FindPackageMorph(hoodiePkg, morphDir + "Hoodie_Fold_remove_JaR.vmi");
                    Hoodie_Retracted = FindPackageMorph(hoodiePkg, morphDir + "Hoodie_Retracted.vmi");
                    Hoodie_Retracted_More = FindPackageMorph(hoodiePkg, morphDir + "Hoodie_Retracted_More.vmi");

                    bool skinMissing = Penis_Skin3 == null;
                    bool hoodieMissing = Hoodie == null || Hoodie_thin == null || Hoodie_Fold_Rem_Base == null || Hoodie_Fold_Rem_JaR == null || Hoodie_Retracted == null || Hoodie_Retracted_More == null;
                    bool coreMissing = Frsk_Scale_Point == null || Frsk_Globe == null || GI_big == null || GI_small == null || PBMFS01 == null;
                    if (skinMissing || hoodieMissing || coreMissing)
                    {
                        // no error and the plugin stays alive: the foreskin code is simply not run and the Foreskin tab says why
                        string msg = "<b>Foreskin is disabled: required morph packages are missing.</b>\n";
                        if (hoodieMissing) msg += "\nMissing Jackaroo.Hoodie_Retracted_More\nhttps://hub.virtamate.com/resources/hoodie-morphs-and-textures.38516/\n";
                        if (skinMissing) msg += "\nMissing VamTastic.Penis_Skin_morphs\nhttps://hub.virtamate.com/resources/penis-skin-morph.37700/\n";
                        if (coreMissing) msg += "\nMissing built-in male genital morphs (Frsk_*, Gl_*, PBMFS01) on this character.\n";
                        msg += "\nDownload the packages and reload the plugin.";
                        SetForeskinDepsMissing(true, msg);
                        cleanup();
                    }
                    else
                    {
                        SetForeskinDepsMissing(false, "");
                        morphs_got=true;
                    }
                }
            }
        }
    }

    private IEnumerator WaitForLoadingComplete()
    {
        while (SuperController.singleton.isLoading)
        {
            isSceneLoaded = false;
            yield return null;
        }

        while (SuperController.singleton.freezeAnimation)
        {
            isSceneLoaded = false;
            yield return null;
        }

        yield return null;

        isSceneLoaded = true;
        syncOtherPersonAtoms();

        // give the scene a few seconds to settle before checking the thigh controls
        yield return new WaitForSecondsRealtime(3f);
        LinkThighControlsToBody();
    }

    // On load (after a short delay), parent links rThighControl and lThighControl to pelvisControl or hipControl so they move with the body.
    // Only thigh controls whose position and rotation are both Off are changed; anything else is left as the scene set it.
    // Only a controller with position and rotation both On counts as a link target; pelvisControl is preferred over hipControl.
    private void LinkThighControlsToBody()
    {
        try
        {
            if (!_linkThighsJSON.val || containingAtom == null || containingAtom.type != "Person") return;

            FreeControllerV3 linkTargetController = null;
            foreach (string name in new[] { "pelvisControl", "hipControl" })
            {
                FreeControllerV3 candidate = containingAtom.freeControllers.FirstOrDefault(fc => fc.name == name);
                if (candidate != null
                    && candidate.currentPositionState == FreeControllerV3.PositionState.On
                    && candidate.currentRotationState == FreeControllerV3.RotationState.On)
                {
                    linkTargetController = candidate;
                    break;
                }
            }
            if (linkTargetController == null) return; // neither is held in place, so nothing sensible to link to

            // link to the controller itself (pelvisControl / hipControl), not to the pelvis / hip physics body
            Rigidbody linkTarget = linkTargetController.GetComponent<Rigidbody>();
            if (linkTarget == null) linkTarget = containingAtom.rigidbodies.FirstOrDefault(rb => rb.name == linkTargetController.name);
            if (linkTarget == null)
            {
                SuperController.LogError($"{nameof(PoleInTheHole)}: could not find a rigidbody for {linkTargetController.name}");
                return;
            }

            foreach (string thighName in new[] { "rThighControl", "lThighControl" })
            {
                FreeControllerV3 thigh = containingAtom.freeControllers.FirstOrDefault(fc => fc.name == thighName);
                if (thigh == null) continue;

                // only touch a thigh control that is switched off
                if (thigh.currentPositionState != FreeControllerV3.PositionState.Off
                    || thigh.currentRotationState != FreeControllerV3.RotationState.Off) continue;

                thigh.SelectLinkToRigidbody(linkTarget);
                thigh.currentPositionState = FreeControllerV3.PositionState.ParentLink;
                thigh.currentRotationState = FreeControllerV3.RotationState.ParentLink;
                if (!_linkedThighs.Contains(thigh)) _linkedThighs.Add(thigh);
                SuperController.LogMessage($"{nameof(PoleInTheHole)}: linked {thighName} to {linkTargetController.name}");
            }
        }
        catch (Exception e)
        {
            SuperController.LogError($"{nameof(PoleInTheHole)}.{nameof(LinkThighControlsToBody)}: {e}");
        }
    }

    // Undoes LinkThighControlsToBody: thigh controls this plugin linked go back to Off/Off, unless the user has changed them since.
    private void UnlinkThighControlsFromBody()
    {
        try
        {
            // thigh controls linked by this plugin, plus any thigh control parent-linked to pelvisControl / hipControl
            // (e.g. saved that way in the scene after the plugin linked it in an earlier session)
            List<FreeControllerV3> toUnlink = new List<FreeControllerV3>(_linkedThighs);
            if (containingAtom != null)
            {
                foreach (string thighName in new[] { "rThighControl", "lThighControl" })
                {
                    FreeControllerV3 t = containingAtom.freeControllers.FirstOrDefault(fc => fc.name == thighName);
                    if (t != null && !toUnlink.Contains(t) && t.linkToRB != null
                        && (t.linkToRB.name == "pelvisControl" || t.linkToRB.name == "hipControl")) toUnlink.Add(t);
                }
            }
            foreach (FreeControllerV3 thigh in toUnlink)
            {
                if (thigh == null) continue;
                if (thigh.currentPositionState != FreeControllerV3.PositionState.ParentLink
                    && thigh.currentRotationState != FreeControllerV3.RotationState.ParentLink) continue;
                thigh.currentPositionState = FreeControllerV3.PositionState.Off;
                thigh.currentRotationState = FreeControllerV3.RotationState.Off;
                SuperController.LogMessage($"{nameof(PoleInTheHole)}: unlinked {thigh.name}");
            }
            _linkedThighs.Clear();
        }
        catch (Exception e)
        {
            SuperController.LogError($"{nameof(PoleInTheHole)}.{nameof(UnlinkThighControlsFromBody)}: {e}");
        }
    }

    public void OnEnable()
    {
        try
        {
            _penisTarget = null;
            syncOtherPersonAtoms();
        }
        catch (Exception e)
        {
            SuperController.LogError($"{nameof(PoleInTheHole)}.{nameof(OnEnable)}: {e}");
        }
    }

    // updates the read-only "Current Adaptation Rate" display, only when the value actually changes
    protected void SetEffectiveRate(float rate)
    {
        if (_effectiveRateJSON != null && Mathf.Abs(_effectiveRateJSON.val - rate) > 0.05f) _effectiveRateJSON.val = rate;
    }

    // Keeps the UI and the debug previews up to date. The last one is drawn here: a translucent x-ray cylinder (same approach as
    // ColliderEditor's previews) through the current penis target point, along the target axis the penis base is aligning itself with.
    void Update()
    {
        try
        {
            SyncForeskinUIVisibility();
            UpdateDebugPrintout();
            UpdateSearchAreaPreview();
            UpdateAllTargetsPreview();
            UpdateInsidePreview();
            UpdateCurvePreview();
            if (_showTargetJSON == null || !_showTargetJSON.val || _penisTarget == null)
            {
                DestroyTargetPreview();
                return;
            }
            if (_targetPreview == null) _targetPreview = CreatePreviewPrimitive(PrimitiveType.Cylinder, new Color(1f, 0.3f, 0.3f, 0.6f), 3001);
            if (_targetCenterPreview == null) _targetCenterPreview = CreatePreviewPrimitive(PrimitiveType.Sphere, new Color(1f, 0.9f, 0.2f, 0.9f), 3002);
            Vector3 previewTargetPoint = _penisTarget.transform.TransformPoint(_targetOffset);
            Vector3 previewAxis = GetEntryAxis(_penisTarget.transform, _targetType);
            _targetPreview.transform.position = previewTargetPoint;
            // a Unity cylinder runs along its local Y axis and is 2 units tall
            _targetPreview.transform.rotation = Quaternion.FromToRotation(Vector3.up, previewAxis);
            _targetPreview.transform.localScale = new Vector3(0.02f, 0.15f, 0.02f);
            // sphere marking the exact target point (centre of the cylinder)
            _targetCenterPreview.transform.position = previewTargetPoint;
            _targetCenterPreview.transform.localScale = Vector3.one * 0.04f;
        }
        catch (Exception e)
        {
            SuperController.LogError($"{nameof(PoleInTheHole)}.{nameof(Update)}: {e}");
        }
    }

    // Translucent cylinder showing the area the penis looks for targets in: centred on Gen1, along its forward axis,
    // reaching "Penis React Height" ahead, "Penis React Behind" behind and "Penis React Radius" out to the side (the same numbers IsTargetInCylinder uses).
    // IsTargetInCylinder tests against exactly this shape.
    protected void UpdateSearchAreaPreview()
    {
        if (_showSearchAreaJSON == null || !_showSearchAreaJSON.val || _gen1 == null)
        {
            DestroySearchAreaPreview();
            return;
        }
        if (_searchAreaPreview == null) _searchAreaPreview = CreatePreviewPrimitive(PrimitiveType.Cylinder, new Color(0.3f, 0.6f, 1f, 0.25f), 3000);

        float radius = _penisRadiusAmountJSON.val;
        float ahead = _penisHeightAmountJSON.val;
        float behind = _penisBehindAmountJSON.val;
        Vector3 forward = _gen1.transform.forward;
        // runs from "behind" to the rear of the base up to "height" in front of it, so its centre is shifted forward
        _searchAreaPreview.transform.position = _gen1.transform.position + forward * ((ahead - behind) * 0.5f);
        // a Unity cylinder runs along its local Y axis, is 2 units tall and 1 unit across
        _searchAreaPreview.transform.rotation = Quaternion.FromToRotation(Vector3.up, forward);
        _searchAreaPreview.transform.localScale = new Vector3(radius * 2f, (ahead + behind) * 0.5f, radius * 2f);
    }

    // Every target the penis is currently looking for (the enabled ones, same as the target search) as a small red sphere
    // at its target point (offset included). The one that has been found is green, with a darker green cylinder along the
    // entry axis the base aligns with for that target.
    protected void UpdateAllTargetsPreview()
    {
        if (_showAllTargetsJSON == null || !_showAllTargetsJSON.val)
        {
            DestroyAllTargetsPreview();
            return;
        }

        List<KeyValuePair<Component, string>> candidates = new List<KeyValuePair<Component, string>>();
        foreach (OtherPersonInfo personInfo in _otherPersons)
        {
            if (!personInfo.enabled || !IsAtomActive(personInfo.PersonAtom)) continue;
            if (_chestEnabledJSON.val) candidates.Add(new KeyValuePair<Component, string>(personInfo.ChestTarget, "Chest"));
            if (_mouthEnabledJSON.val) candidates.Add(new KeyValuePair<Component, string>(personInfo.MouthTarget, "Mouth"));
            if (_vaginaEnabledJSON.val && personInfo.IsFemale) candidates.Add(new KeyValuePair<Component, string>(personInfo.VaginaTarget, "Vagina"));
            if (_anusEnabledJSON.val) candidates.Add(new KeyValuePair<Component, string>(personInfo.AnusTarget, "Anus"));
            if (_rHandEnabledJSON.val) candidates.Add(new KeyValuePair<Component, string>(personInfo.RHandTarget, "rHand"));
            if (_lHandEnabledJSON.val) candidates.Add(new KeyValuePair<Component, string>(personInfo.LHandTarget, "lHand"));
            if (_rFootEnabledJSON.val) candidates.Add(new KeyValuePair<Component, string>(personInfo.RFootTarget, "rFoot"));
            if (_lFootEnabledJSON.val) candidates.Add(new KeyValuePair<Component, string>(personInfo.LFootTarget, "lFoot"));
        }
        if (_customTarget != null && IsAtomActive(_customTargetAtom)) candidates.Add(new KeyValuePair<Component, string>(_customTarget, "Custom"));
        candidates.RemoveAll(c => c.Key == null);

        // one marker per candidate, reused between frames
        while (_allTargetMarkers.Count < candidates.Count)
            _allTargetMarkers.Add(CreatePreviewPrimitive(PrimitiveType.Sphere, Color.red, 3002));
        while (_allTargetMarkers.Count > candidates.Count)
        {
            Destroy(_allTargetMarkers[_allTargetMarkers.Count - 1]);
            _allTargetMarkers.RemoveAt(_allTargetMarkers.Count - 1);
        }

        Component found = null;
        string foundType = null;
        for (int i = 0; i < candidates.Count; i++)
        {
            Component target = candidates[i].Key;
            string type = candidates[i].Value;
            bool isFound = _penisTarget != null && target == _penisTarget && type == _targetType;
            if (isFound) { found = target; foundType = type; }

            GameObject marker = _allTargetMarkers[i];
            marker.transform.position = target.transform.TransformPoint(GetOffset(type, target));
            marker.transform.localScale = Vector3.one * (isFound ? 0.045f : 0.03f);
            marker.GetComponent<Renderer>().material.color = isFound ? new Color(0.2f, 1f, 0.2f, 0.9f) : new Color(1f, 0.15f, 0.15f, 0.7f);
        }

        if (found == null)
        {
            if (_foundAxisPreview != null) { Destroy(_foundAxisPreview); _foundAxisPreview = null; }
            return;
        }
        if (_foundAxisPreview == null) _foundAxisPreview = CreatePreviewPrimitive(PrimitiveType.Cylinder, new Color(0.05f, 0.55f, 0.25f, 0.6f), 3001);
        _foundAxisPreview.transform.position = found.transform.TransformPoint(GetOffset(foundType, found));
        _foundAxisPreview.transform.rotation = Quaternion.FromToRotation(Vector3.up, GetEntryAxis(found.transform, foundType));
        _foundAxisPreview.transform.localScale = new Vector3(0.02f, 0.15f, 0.02f);
    }

    // Sphere on the penis tip while there is a target: green when the target counts as inside (the tip has passed the
    // target point along its forward direction and, for targets with a trigger, the trigger is active), orange when not.
    protected void UpdateInsidePreview()
    {
        if (_showInsideJSON == null || !_showInsideJSON.val || _penisTarget == null || _penisTip == null)
        {
            DestroyInsidePreview();
            return;
        }
        if (_insidePreview == null) _insidePreview = CreatePreviewPrimitive(PrimitiveType.Sphere, Color.white, 3003);

        _insidePreview.transform.position = _penisTip.transform.position;
        _insidePreview.transform.localScale = Vector3.one * 0.035f;
        // "inside" is two things: the tip is past the target point / within the inside radius (geometry), and for targets with
        // a trigger (mouth, vagina, anus, ...) that trigger is active. Green needs both; the other colours show which one is missing.
        bool geometryInside = _shouldBeInsideTarget;
        bool triggerActive = _targetTrigger != null && _targetTrigger.active;
        Color stateColor;
        if (_tipCylMidInside && !_tipCylTipInside) stateColor = new Color(1f, 0.1f, 0.1f, 0.9f); // red: mid inside the cylinder, tip outside it
        else if (_isInsideTarget) stateColor = new Color(0.2f, 1f, 0.2f, 0.9f);       // green: inside
        else if (geometryInside) stateColor = new Color(1f, 0.9f, 0.1f, 0.8f);         // yellow: geometry inside, trigger not active
        else if (triggerActive) stateColor = new Color(0.2f, 0.6f, 1f, 0.8f);          // blue: trigger active, geometry not inside
        else stateColor = new Color(1f, 0.6f, 0.1f, 0.7f);                             // orange: neither
        _insidePreview.GetComponent<Renderer>().material.color = stateColor;
        UpdateTipCylinderPreview();

        // the "Inside Radius" around the target point, same colour code
        if (_insideRadiusJSON.val > 0f)
        {
            if (_insideRadiusPreview == null) _insideRadiusPreview = CreatePreviewPrimitive(PrimitiveType.Sphere, Color.white, 3000);
            _insideRadiusPreview.transform.position = _penisTarget.transform.TransformPoint(_targetOffset);
            _insideRadiusPreview.transform.localScale = Vector3.one * (_insideRadiusJSON.val * 0.02f); // diameter = 2 x radius, cm to m
            Color radiusColor = stateColor;
            radiusColor.a = 0.2f;
            _insideRadiusPreview.GetComponent<Renderer>().material.color = radiusColor;
        }
        else if (_insideRadiusPreview != null)
        {
            Destroy(_insideRadiusPreview);
            _insideRadiusPreview = null;
        }
    }

    // The inside cylinder (see DetectTipOutOfCylinder), drawn with "Show Inside State": red while the mid is inside it and the tip is
    // not, green while both are inside, pale otherwise.
    protected GameObject _tipCylPreview;
    protected Mesh _tipCylMesh;
    protected float _tipCylMeshBottom = -1f, _tipCylMeshTop = -1f, _tipCylMeshHeight = -1f;
    protected void UpdateTipCylinderPreview()
    {
        if (!_tipCylValid || _penisTarget == null)
        {
            if (_tipCylPreview != null) { Destroy(_tipCylPreview); _tipCylPreview = null; _tipCylMesh = null; }
            return;
        }
        float bottom = _tipCylBottomJSON.val * 0.01f;
        float top = _tipCylTopJSON.val * 0.01f;
        if (_tipCylPreview == null)
        {
            _tipCylPreview = CreatePreviewPrimitive(PrimitiveType.Cylinder, Color.white, 3000);
            _tipCylMesh = null;
        }
        // the mesh is built at real size (base at the origin, along +Y) and only rebuilt when a size changes noticeably
        if (_tipCylMesh == null || Mathf.Abs(bottom - _tipCylMeshBottom) > 0.0005f || Mathf.Abs(top - _tipCylMeshTop) > 0.0005f || Mathf.Abs(_tipCylHeight - _tipCylMeshHeight) > 0.002f)
        {
            _tipCylMesh = BuildTaperedCylinderMesh(bottom, top, _tipCylHeight);
            _tipCylMeshBottom = bottom; _tipCylMeshTop = top; _tipCylMeshHeight = _tipCylHeight;
            _tipCylPreview.GetComponent<MeshFilter>().mesh = _tipCylMesh;
        }
        _tipCylPreview.transform.position = _tipCylBase;
        _tipCylPreview.transform.rotation = Quaternion.FromToRotation(Vector3.up, _tipCylAxis);
        _tipCylPreview.transform.localScale = Vector3.one;
        Color color;
        if (_tipCylMidInside && !_tipCylTipInside) color = new Color(1f, 0.1f, 0.1f, 0.25f);
        else if (_tipCylMidInside) color = new Color(0.2f, 1f, 0.2f, 0.2f);
        else color = new Color(0.8f, 0.8f, 1f, 0.15f);
        _tipCylPreview.GetComponent<Renderer>().material.color = color;
    }

    // open-ended tube from a circle of radius `bottom` at the origin to one of radius `top` at +Y * height; both sides of the surface are drawn
    protected static Mesh BuildTaperedCylinderMesh(float bottom, float top, float height)
    {
        const int segments = 32;
        Vector3[] vertices = new Vector3[segments * 2];
        int[] triangles = new int[segments * 12];
        for (int i = 0; i < segments; i++)
        {
            float a = i * 2f * Mathf.PI / segments;
            float c = Mathf.Cos(a), sn = Mathf.Sin(a);
            vertices[i * 2] = new Vector3(c * bottom, 0f, sn * bottom);
            vertices[i * 2 + 1] = new Vector3(c * top, height, sn * top);
            int b0 = i * 2, t0 = i * 2 + 1, b1 = ((i + 1) % segments) * 2, t1 = b1 + 1;
            int k = i * 12;
            triangles[k] = b0; triangles[k + 1] = t0; triangles[k + 2] = t1;
            triangles[k + 3] = b0; triangles[k + 4] = t1; triangles[k + 5] = b1;
            triangles[k + 6] = b0; triangles[k + 7] = t1; triangles[k + 8] = t0;
            triangles[k + 9] = b0; triangles[k + 10] = b1; triangles[k + 11] = t1;
        }
        Mesh mesh = new Mesh();
        mesh.vertices = vertices;
        mesh.triangles = triangles;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    protected void DestroyInsidePreview()
    {
        if (_tipCylPreview != null)
        {
            Destroy(_tipCylPreview);
            _tipCylPreview = null;
        }
        if (_insideRadiusPreview != null)
        {
            Destroy(_insideRadiusPreview);
            _insideRadiusPreview = null;
        }
        if (_insidePreview != null)
        {
            Destroy(_insidePreview);
            _insidePreview = null;
        }
    }

    protected void DestroyAllTargetsPreview()
    {
        foreach (GameObject marker in _allTargetMarkers)
        {
            if (marker != null) Destroy(marker);
        }
        _allTargetMarkers.Clear();
        if (_foundAxisPreview != null)
        {
            Destroy(_foundAxisPreview);
            _foundAxisPreview = null;
        }
    }

    // Line along the bezier the penis follows to its target, only visible while the curve bend is actually applied:
    // orange normally, green when the bend direction is forced (own hands / mouth).
    protected void UpdateCurvePreview()
    {
        if (_showCurveJSON == null || !_showCurveJSON.val || !_curveActive)
        {
            DestroyCurvePreview();
            return;
        }
        if (_curveLine == null)
        {
            GameObject lineObject = new GameObject("PoleInTheHoleCurve");
            _curveLine = lineObject.AddComponent<LineRenderer>();
            // same always-on-top shader as the other previews (see CreatePreviewPrimitive)
            Shader shader = Shader.Find("Battlehub/RTGizmos/Handles");
            Material material = new Material(shader != null ? shader : Shader.Find("Sprites/Default"));
            if (shader != null)
            {
                material.SetFloat("_Offset", 1f);
                material.SetFloat("_MinAlpha", 1f);
            }
            material.renderQueue = 3003;
            _curveLine.material = material;
            _curveLine.useWorldSpace = true;
            _curveLine.startWidth = 0.006f;
            _curveLine.endWidth = 0.006f;
            _curveLine.startColor = Color.white;
            _curveLine.endColor = Color.white;
        }
        // the colour goes through the material, like the other previews
        _curveLine.material.color = _curveForcedSide ? new Color(0.2f, 1f, 0.2f, 0.9f) : new Color(1f, 0.6f, 0.1f, 0.9f);
        const int segments = 24;
        _curveLine.positionCount = segments + 1;
        for (int i = 0; i <= segments; i++)
        {
            float t = i / (float)segments;
            float u = 1f - t;
            _curveLine.SetPosition(i, u * u * _curveP0 + 2f * u * t * _curveP1 + t * t * _curveP2);
        }
    }

    protected void DestroyCurvePreview()
    {
        if (_curveLine != null)
        {
            Destroy(_curveLine.gameObject);
            _curveLine = null;
        }
    }

    protected void DestroySearchAreaPreview()
    {
        if (_searchAreaPreview != null)
        {
            Destroy(_searchAreaPreview);
            _searchAreaPreview = null;
        }
    }

    protected GameObject CreatePreviewPrimitive(PrimitiveType type, Color color, int renderQueue)
    {
        GameObject preview = GameObject.CreatePrimitive(type);
        Collider previewCollider = preview.GetComponent<Collider>();
        if (previewCollider != null)
        {
            previewCollider.enabled = false;
            Destroy(previewCollider);
        }
        Shader shader = Shader.Find("Battlehub/RTGizmos/Handles");
        Material material = new Material(shader != null ? shader : Shader.Find("Standard"));
        material.color = color;
        if (shader != null)
        {
            material.SetFloat("_Offset", 1f);
            material.SetFloat("_MinAlpha", 1f);
        }
        material.renderQueue = renderQueue;
        preview.GetComponent<Renderer>().material = material;
        return preview;
    }

    protected void DestroyTargetPreview()
    {
        if (_targetPreview != null)
        {
            Destroy(_targetPreview);
            _targetPreview = null;
        }
        if (_targetCenterPreview != null)
        {
            Destroy(_targetCenterPreview);
            _targetCenterPreview = null;
        }
    }

    // removes every preview and gives the morphs and penis collisions back; shared by OnDisable and OnDestroy
    protected void ReleaseEverything()
    {
        DestroyCurvePreview();
        DestroyTargetPreview();
        DestroySearchAreaPreview();
        DestroyAllTargetsPreview();
        DestroyInsidePreview();
        // A base alignment in progress holds the penis base at a world position (position state On). Left like that with the
        // plugin off, the base would stay behind when the person moves, so put it back at rest and hand the position state back.
        if (_baseAlignActive && _penisBase != null && _pelvis != null)
        {
            Vector3 restPos = BaseRestFrameOrigin() + _pelvis.transform.TransformVector(_baseRestLocal);
            _baseAlignActive = false;
            _baseAlignOffsetLocal = Vector3.zero;
            _baseRaiseOffsetLocal = Vector3.zero;
            _smoothedDesiredLocal = Vector3.zero;
            _penisBase.transform.position = restPos;
            _penisBase.currentPositionState = _baseAlignPrevState;
        }
        if (containingAtom && containingAtom.type == "Person" && (!IsFemale(containingAtom) || _ForeskinAnyGenderEnabledJSON.val))
        {
            cleanup();
            if (_gen1 && _gen2 && _gen3)
            {
                _gen1.detectCollisions = true;
                _gen2.detectCollisions = true;
                _gen3.detectCollisions = true;
            }
        }
    }

    public void OnDisable()
    {
        try
        {
            ReleaseEverything();
        }
        catch (Exception e)
        {
            SuperController.LogError($"{nameof(PoleInTheHole)}.{nameof(OnDisable)}: {e}");
        }
    }

    public void OnDestroy()
    {
        try
        {
            if (_tabBar != null) Destroy(_tabBar);
            if (SuperController.singleton != null)
            {
                SuperController.singleton.onAtomUIDsChangedHandlers -= onAtomUIDsChanged;
            }
            ReleaseEverything();
        }
        catch (Exception e)
        {
            SuperController.LogError($"{nameof(PoleInTheHole)}.{nameof(OnDestroy)}: {e}");
        }
    }

    public void cleanup()
    {
        if (containingAtom == null || containingAtom.type != "Person") return;
        DAZMorph[] morphs = { Frsk_Scale_Point, Frsk_Globe, GI_big, GI_small, Penis_Skin3, PBMFS01,
            Hoodie, Hoodie_thin, Hoodie_Fold_Rem_Base, Hoodie_Fold_Rem_JaR, Hoodie_Retracted, Hoodie_Retracted_More };
        foreach (DAZMorph morph in morphs)
        {
            if (morph != null) morph.morphValue = 0f;
        }
        for (int i = 0; i < _alternateMorphs.Count; i++)
        {
            if (_alternateMorphs[i] != null) _alternateMorphs[i].morphValue = 0f;
        }
        ReleaseCustomMorph();
    }

    // gives the custom morph back the value it had before the plugin took it over
    protected void ReleaseCustomMorph()
    {
        if (_customMorph != null) _customMorph.morphValue = _customMorphOriginalValue;
        _customMorph = null;
        _customMorphName = null;
    }

    // the morph picked for "Custom Morph", looked up again whenever the pick changes; null when none is picked
    protected DAZMorph GetCustomMorph()
    {
        string name = _foreskinCustomMorphChooser.val;
        if (string.IsNullOrEmpty(name) || Selector == null || Selector.morphsControlMaleUI == null) return null;
        if (_customMorph == null || _customMorphName != name)
        {
            // the previous pick goes back to the value it had
            ReleaseCustomMorph();
            _customMorph = Selector.morphsControlMaleUI.GetMorphByDisplayName(name);
            _customMorphName = name;
            if (_customMorph != null) _customMorphOriginalValue = _customMorph.morphValue;
        }
        return _customMorph;
    }

    public Vector3 GetOffset(string targetType)
    {
        Vector3 offset = new Vector3(0f, 0f, 0f);
        if (targetType == "Chest")
        {
            offset = new Vector3( _chestOffsetXJSON.val, _chestOffsetYJSON.val, _chestOffsetZJSON.val);
        }
        else if (targetType == "Mouth")
        {
            offset = new Vector3( _mouthOffsetXJSON.val, _mouthOffsetYJSON.val, _mouthOffsetZJSON.val);
        }
        else if (targetType == "Vagina")
        {
            offset =  new Vector3(_vaginaOffsetXJSON.val, _vaginaOffsetYJSON.val, _vaginaOffsetZJSON.val);
        }
        else if (targetType == "Anus")
        {
            offset =  new Vector3(_anusOffsetXJSON.val, _anusOffsetYJSON.val, _anusOffsetZJSON.val);
        }
        else if (targetType == "rHand")
        {
            offset =  new Vector3(_handOffsetXJSON.val, _handOffsetYJSON.val, _handOffsetZJSON.val);
        }
        else if (targetType == "lHand")
        {
            // swap x axis for left hand
            offset =  new Vector3(-_handOffsetXJSON.val, _handOffsetYJSON.val, _handOffsetZJSON.val);
        }
        else if (targetType == "rightVRHand")
        {
            offset =  new Vector3(_VRhandOffsetXJSON.val, _VRhandOffsetYJSON.val, _VRhandOffsetZJSON.val);
        }
        else if (targetType == "leftVRHand")
        {
            // swap x axis for left hand
            offset =  new Vector3(-_VRhandOffsetXJSON.val, _VRhandOffsetYJSON.val, _VRhandOffsetZJSON.val);
        }
        else if (targetType == "rFoot")
        {
            offset =  new Vector3(_footOffsetXJSON.val, _footOffsetYJSON.val, _footOffsetZJSON.val);
        }
        else if (targetType == "lFoot")
        {
            // swap x axis for left Foot
            offset =  new Vector3(-_footOffsetXJSON.val, _footOffsetYJSON.val, _footOffsetZJSON.val);
        }
        else if (targetType == "Custom")
        {
            offset =  new Vector3(_customTargetOffsetXJSON.val, _customTargetOffsetYJSON.val, _customTargetOffsetZJSON.val);
        }
        return offset * 0.01f; // cm to m
    }

    // The target point offset for a specific target: hands and feet use the point measured from their own skeleton when
    // "Auto Hand/Foot Offset" is on (and the skeleton could be measured), everything else the manual sliders.
    public Vector3 GetOffset(string targetType, Component target)
    {
        if (_autoGripOffsetJSON.val && (targetType == "rHand" || targetType == "lHand" || targetType == "rFoot" || targetType == "lFoot"))
        {
            try
            {
                Vector3 autoOffset;
                if (TryGetAutoOffset(target, out autoOffset) && !float.IsNaN(autoOffset.x + autoOffset.y + autoOffset.z)) return autoOffset;
            }
            catch (Exception e)
            {
                if (!_gripErrorLogged) SuperController.LogError($"{nameof(PoleInTheHole)}.{nameof(TryGetAutoOffset)}: {e}");
                _gripErrorLogged = true;
            }
        }
        return GetOffset(targetType);
    }

    protected bool _onlyUpgradeTarget;
    protected const float HandSwitchMargin = 0.02f; // m: how much closer another hand must be to take over from the held one

    // mouth and vagina are preferred over other targets, hands (and VR hands) least
    protected static int TargetPriority(string targetType)
    {
        if (targetType == "Mouth" || targetType == "Vagina") return 2;
        if (targetType != null && targetType.EndsWith("Hand")) return 0;
        return 1;
    }

    protected void potentialTargetUpdate(Component potentialTarget, string targetType, Atom PersonAtom, Trigger trigger=null)
    {
        targetOffset = GetOffset(targetType, potentialTarget);
        targetDistance = (_penisTip.transform.position - potentialTarget.transform.TransformPoint(targetOffset)).magnitude;
        targetWithinDistance = (targetDistance < _minTargetDistanceJSON.val * 0.01f) || (_minTargetDistanceJSON.val <= 0f);
        targetIsNearer = true;
        if (_penisTarget != null)
        {
            int candidatePriority = TargetPriority(targetType);
            int currentPriority = TargetPriority(_targetType);
            if (candidatePriority != currentPriority)
            {
                targetIsNearer = candidatePriority > currentPriority;
            }
            else
            {
                float heldDistance = (_penisTip.transform.position - _penisTarget.transform.TransformPoint(_targetOffset)).magnitude;
                if (!_onlyUpgradeTarget)
                {
                    targetIsNearer = targetDistance < heldDistance;
                }
                else if (candidatePriority == 0)
                {
                    // holding a hand and looking at other hands: the one closest to the tip wins, with a small margin so two
                    // hands at about the same distance do not make the target flip back and forth, even if the tip is inside the held one.
                    targetIsNearer = targetDistance < heldDistance - HandSwitchMargin;
                }
                else
                {
                    // when only looking for a better target than the held one, an equal one never replaces it
                    targetIsNearer = false;
                }
            }
        }

        // THIS SETS THE TARGET
        if (IsTargetInCylinder(potentialTarget.transform.TransformPoint(targetOffset), _gen1.transform, _penisRadiusAmountJSON.val, _penisBehindAmountJSON.val) && targetWithinDistance && targetIsNearer)
        {
            _penisTarget = potentialTarget;
            _targetOffset = targetOffset;
            _targetDistance = targetDistance;
            _targetType = targetType;
            _targetTrigger = trigger;
            _targetAtom = PersonAtom;
        }
    }

    protected void potentialForeskinTargetUpdate(Component potentialTarget, string targetType)
    {
        targetOffset = GetOffset(targetType, potentialTarget);
        _foreskintargetOffset = GetOffset(_foreskintargetType, _foreskinTarget); // need to update offset if changed interactively
        targetDistance = (_penisBase.transform.position - potentialTarget.transform.TransformPoint(targetOffset)).magnitude;
        targetWithinDistance = (targetDistance < _minTargetDistanceJSON.val * 0.01f) || (_minTargetDistanceJSON.val <= 0f);
        targetIsNearer = targetDistance < _foreskintargetDistance;

        // THIS SETS FORESKIN TARGET
        if (IsTargetInCylinder(potentialTarget.transform.TransformPoint(targetOffset), _penisBase.transform,_foreskinRadiusAmountJSON.val) && targetWithinDistance && targetIsNearer)
        {
            _foreskinTarget = potentialTarget;
            _foreskintargetOffset = targetOffset;
            _foreskintargetType = targetType;

            if ( (_foreSkinTargetEntryOffset > _targetTipToBaseDistance - targetDistance || _foreSkinTargetEntryOffset == 0)  && _targetTipToBaseDistance - targetDistance > 0 )
            {
                _foreSkinTargetEntryOffset = _targetTipToBaseDistance - targetDistance;
            }
            _foreskintargetDistance = targetDistance + _foreSkinTargetEntryOffset;
        }
    }

    protected void syncInsideState()
    {
        if (_penisTarget != null)
        {
            Vector3 toTargetPoint = _penisTarget.transform.TransformPoint(_targetOffset) - _penisTip.transform.position;
            // inside once the tip has passed the target point, or is within "Inside Radius" of it (0 = only the first rule)
            _shouldBeInsideTarget = Vector3.Dot(toTargetPoint, _penisTip.transform.forward) <= 0.0f
                || (_insideRadiusJSON.val > 0f && toTargetPoint.magnitude <= _insideRadiusJSON.val * 0.01f);
            _isInsideTarget = _shouldBeInsideTarget;
            if (_targetTrigger != null)
            {
                _isInsideTarget = _isInsideTarget && _targetTrigger.active;
            }
        }
        else
        {
            _shouldBeInsideTarget = false;
            _isInsideTarget = false;
        }
    }

    protected void syncPenisTarget()
    {
        try
        {
            _targetTipToBaseDistance = (_gen1.transform.position - _penisTip.transform.position).magnitude + 0.08f;

            // let go of a target whose person has been switched off (the person list is only rebuilt when atoms are added/removed)
            if (_penisTarget != null && !IsAtomActive(_targetAtom))
            {
                _penisTarget = null;
            }

            if (_penisTarget != null)
            {
                _targetOffset = GetOffset(_targetType, _penisTarget); // need to update offset if changed interactively
                _targetDistance = (_penisTip.transform.position - _penisTarget.transform.TransformPoint(_targetOffset)).magnitude;
                syncInsideState();
                if (!_isInsideTarget) // only consider retargeting outside of target
                {
                    if (_targetDistance > _minRetargetDistanceJSON.val * 0.01f || !IsTargetInCylinder(_penisTarget.transform.TransformPoint(_targetOffset), _gen1.transform, _penisRadiusAmountJSON.val, _penisBehindAmountJSON.val))
                    {
                        _penisTarget = null;
                    }
                }
            }

            // while holding a hand target (whether or not the tip is inside it), keep looking for a mouth or vagina to switch to
            _onlyUpgradeTarget = _penisTarget != null;
            if (_penisTarget == null || TargetPriority(_targetType) == 0)
            {
                if (_penisTarget == null) _targetTrigger = null;
                foreach (OtherPersonInfo personInfo in _otherPersons)
                {
                    if (personInfo.enabled && IsAtomActive(personInfo.PersonAtom))
                    {
                        if (_chestEnabledJSON.val)
                        {
                            potentialTargetUpdate(personInfo.ChestTarget, "Chest", personInfo.PersonAtom, personInfo.ChestTrigger);
                        }
                        if (_mouthEnabledJSON.val)
                        {
                            potentialTargetUpdate(personInfo.MouthTarget, "Mouth", personInfo.PersonAtom, personInfo.MouthTrigger);
                        }
                        if (_vaginaEnabledJSON.val && personInfo.IsFemale)
                        {
                            potentialTargetUpdate(personInfo.VaginaTarget, "Vagina", personInfo.PersonAtom, personInfo.VaginaTrigger);
                        }
                        if (_anusEnabledJSON.val)
                        {
                            potentialTargetUpdate(personInfo.AnusTarget, "Anus", personInfo.PersonAtom, personInfo.AnusTrigger);
                        }
                        if (_rHandEnabledJSON.val)
                        {
                            potentialTargetUpdate(personInfo.RHandTarget, "rHand", personInfo.PersonAtom, personInfo.RHandTrigger);
                        }
                        if (_lHandEnabledJSON.val)
                        {
                            potentialTargetUpdate(personInfo.LHandTarget, "lHand", personInfo.PersonAtom, personInfo.LHandTrigger);
                        }
                        if (_rFootEnabledJSON.val)
                        {
                            potentialTargetUpdate(personInfo.RFootTarget, "rFoot", personInfo.PersonAtom, personInfo.RFootTrigger);
                        }
                        if (_lFootEnabledJSON.val)
                        {
                            potentialTargetUpdate(personInfo.LFootTarget, "lFoot", personInfo.PersonAtom, personInfo.LFootTrigger);
                        }
                    }
                }
                if (_customTarget != null && IsAtomActive(_customTargetAtom))
                {
                    potentialTargetUpdate(_customTarget, "Custom", _customTargetAtom);
                }
                syncInsideState();
            }

            _foreskinTarget = null;
            // a minimum target distance of 0 means unlimited, so start from a large finite search limit (10 m)
            _foreskintargetDistance = _minTargetDistanceJSON.val > 0f ? _minTargetDistanceJSON.val * 0.01f : 10f;
            foreach (OtherPersonInfo personInfo in _otherPersons)
            {
                if (!IsAtomActive(personInfo.PersonAtom)) continue;
                if(personInfo.PersonAtom != containingAtom)
                {
                    potentialForeskinTargetUpdate(personInfo.ChestTarget, "Chest");
                    potentialForeskinTargetUpdate(personInfo.VaginaTarget, "Vagina");
                    potentialForeskinTargetUpdate(personInfo.AnusTarget, "Anus");
                    potentialForeskinTargetUpdate(personInfo.RFootTarget, "rFoot");
                    potentialForeskinTargetUpdate(personInfo.LFootTarget, "lFoot");
                }
                potentialForeskinTargetUpdate(personInfo.MouthTarget, "Mouth");
                potentialForeskinTargetUpdate(personInfo.RHandTarget, "rHand");
                potentialForeskinTargetUpdate(personInfo.LHandTarget, "lHand");
            }
            potentialForeskinTargetUpdate(SuperController.singleton.leftHand, "leftVRHand");
            potentialForeskinTargetUpdate(SuperController.singleton.rightHand, "rightVRHand");

            if (_customTarget != null && IsAtomActive(_customTargetAtom))
            {
                potentialForeskinTargetUpdate(_customTarget, "Custom");
            }
            _foreSkinTargetFromBaseDistance = Mathf.Lerp(_foreSkinTargetFromBaseDistance, _foreskintargetDistance, _morphSpeedJSON.val * Time.deltaTime);
        }
        catch (Exception e)
        {
            SuperController.LogError($"{nameof(PoleInTheHole)}.{nameof(syncPenisTarget)}: {e}");
        }
    }

    // Smooths the switch between the resting pose (pointing up at the chest) and tracking a target. The rest pose sets mid and tip
    // rotations directly and tracking aims the bones straight at the target, so on a switch they jumped. For
    // "Rest / Track Transition Time" after every switch the base, mid and tip are low-pass filtered from where they were last
    // physics frame, and the filter is off the rest of the time so normal tracking speed is unchanged.
    protected bool _wasLookingAtTarget;
    protected float _transitionTimer;
    protected float _prevRotTime = -1f;
    protected Quaternion _prevBaseRot, _prevMidRot, _prevTipRot;

    protected void SmoothRestTrackTransition(bool lookAtTarget)
    {
        float dt = Time.fixedDeltaTime;
        if (lookAtTarget != _wasLookingAtTarget)
        {
            _wasLookingAtTarget = lookAtTarget;
            _transitionTimer = _transitionTimeJSON.val * 1.5f; // ~3 time constants, so the filter has nearly caught up when it is switched off
        }
        // only when the previous frame's rotations were recorded by this method just before (not after an early return)
        bool prevValid = Time.fixedTime - _prevRotTime <= dt * 2.5f;
        if (_transitionTimer > 0f)
        {
            if (prevValid && _transitionTimeJSON.val > 0f && _penisBaseRotationControlJSON.val)
            {
                float fac = 1f - Mathf.Exp(-dt / (_transitionTimeJSON.val / 3f));
                if (_penisBase.currentRotationState != FreeControllerV3.RotationState.Off) _penisBase.transform.rotation = Quaternion.Slerp(_prevBaseRot, _penisBase.transform.rotation, fac);
                if (_penisMid.currentRotationState != FreeControllerV3.RotationState.Off) _penisMid.transform.rotation = Quaternion.Slerp(_prevMidRot, _penisMid.transform.rotation, fac);
                if (_penisTip.currentRotationState != FreeControllerV3.RotationState.Off) _penisTip.transform.rotation = Quaternion.Slerp(_prevTipRot, _penisTip.transform.rotation, fac);
            }
            _transitionTimer -= dt;
        }
        _prevBaseRot = _penisBase.transform.rotation;
        _prevMidRot = _penisMid.transform.rotation;
        _prevTipRot = _penisTip.transform.rotation;
        _prevRotTime = Time.fixedTime;
    }

    // Pop out detection. A pop out is the penis having been properly inside its target and then losing it, so
    // detection is armed only once the tip has stayed inside for "Inside Time" (this stops the approach from the
    // side, or a brief touch, from arming it), and the pop back in (collisions off, adaptation rate 100) only starts
    // once the tip has then been outside for "Outside Time" in a row. Once started it is held for PopOutHoldTime
    // instead of lasting a single physics frame.
    // "Inside" is the plugin's inside state (_isInsideTarget): the tip past the target point / inside the inside radius,
    // and for targets with a trigger (mouth, vagina, anus) the trigger being active too.
    protected const float PopOutHoldTime = 0.3f;
    protected Component _popOutTarget;
    protected float _popOutInsideTime;
    protected float _popOutOutsideTime;
    protected bool _popOutArmed;
    protected float _popOutHold;

    protected void ResetPopOut()
    {
        _popOutTarget = null;
        _popOutInsideTime = 0f;
        _popOutOutsideTime = 0f;
        _popOutArmed = false;
        _popOutHold = 0f;
    }

    protected bool DetectPopOut()
    {
        if (!_avoidPopOutJSON.val || _penisTarget == null)
        {
            ResetPopOut();
            return false;
        }
        if (_popOutTarget != _penisTarget)
        {
            ResetPopOut();
            _popOutTarget = _penisTarget;
        }

        if (_isInsideTarget) // the same inside state "Show Inside State" shows
        {
            _popOutInsideTime += Time.fixedDeltaTime;
            if (_popOutInsideTime >= _popOutInsideTimeJSON.val) _popOutArmed = true;
            _popOutOutsideTime = 0f;
            _popOutHold = 0f; // inside again, the pop out is over
            return false;
        }
        _popOutInsideTime = 0f;

        // armed (was inside long enough) and now outside long enough: start the pop back in
        if (_popOutArmed && _popOutHold <= 0f)
        {
            _popOutOutsideTime += Time.fixedDeltaTime;
            if (_popOutOutsideTime >= _popOutOutsideTimeJSON.val) _popOutHold = PopOutHoldTime;
        }
        if (_popOutHold > 0f)
        {
            _popOutHold -= Time.fixedDeltaTime;
            if (_popOutHold <= 0f)
            {
                // wait to be inside long enough again before the next detection
                _popOutArmed = false;
                _popOutOutsideTime = 0f;
            }
            return true;
        }
        return false;
    }

    // Tip-follows-mid check for the vagina and anus. A cylinder is projected from the entrance (the target point) into the body
    // along the target's entry axis: "Bottom Radius" wide at the entrance, "Top Radius" wide at its far end, and as long as the
    // penis. When the middle of the penis (Gen2) is inside it, the tip (Gen3) must be inside it as well; if it is not, the penis
    // has folded and the tip is outside the body. Returns true while collisions should be off so the tip can get back in: at
    // most TipCylMaxOffTime in a row, then collisions stay on until the tip is back inside.
    protected const float TipCylMaxOffTime = 1.5f;
    protected bool _tipCylMidInside;   // the middle is inside the cylinder
    protected bool _tipCylTipInside;   // the tip is inside the cylinder
    protected bool _tipCylCorrecting;  // collisions are off because of this check
    protected float _tipCylTipOff, _tipCylMidOff, _tipCylTipDepth, _tipCylMidDepth; // metres off the axis / past the entrance
    protected float _tipCylHeight;     // the cylinder's length = the penis length
    protected float _tipCylOffTime;
    protected Atom _tipCylBodyRefAtom;     // the target person _tipCylBodyRef was looked up on
    protected Rigidbody _tipCylBodyRef;    // their abdomen (or hip / pelvis): tells which end of the entry axis is into the body
    protected bool _tipCylValid;       // the cylinder below was worked out in the last fixed update (for the preview)
    protected Vector3 _tipCylBase, _tipCylAxis; // centre of the entrance end, and the direction into the body

    // inside when between the two ends and no further from the axis than the radius at that depth
    protected static bool PointInTaperedCylinder(Vector3 point, Vector3 baseCentre, Vector3 axis, float bottom, float top, float height, out float depth, out float off)
    {
        Vector3 rel = point - baseCentre;
        depth = Vector3.Dot(rel, axis);
        off = (rel - axis * depth).magnitude;
        if (height <= 0.0001f || depth < 0f || depth > height) return false;
        return off <= Mathf.Lerp(bottom, top, depth / height);
    }

    // The current (vagina / anus) target's entry axis, pointing into the body: the end of the axis that points at the target
    // person's own abdomen. That only depends on the target's body, never on where the penis is, so it cannot flip over as the
    // penis moves.
    protected Vector3 OrificeInwardAxis(Vector3 targetPoint)
    {
        Vector3 inward = GetEntryAxis(_penisTarget.transform, _targetType).normalized;
        if (_tipCylBodyRefAtom != _targetAtom)
        {
            _tipCylBodyRefAtom = _targetAtom;
            _tipCylBodyRef = null;
            if (_targetAtom != null)
            {
                foreach (string refName in new string[] { "abdomen", "abdomen2", "hip", "pelvis" })
                {
                    _tipCylBodyRef = _targetAtom.rigidbodies.FirstOrDefault(rb => rb.name == refName);
                    if (_tipCylBodyRef != null) break;
                }
            }
        }
        if (_tipCylBodyRef != null && Vector3.Dot(inward, _tipCylBodyRef.position - targetPoint) < 0f) inward = -inward;
        return inward;
    }

    // vagina / anus aim point (see FixedUpdate), for the debug dump
    protected float _orificeAimDepth;
    protected Vector3 _orificeAimPoint;

    protected bool DetectTipOutOfCylinder()
    {
        _tipCylMidInside = false;
        _tipCylTipInside = true;
        _tipCylValid = false;
        if (!_tipCylEnabledJSON.val || _penisTarget == null || (_targetType != "Vagina" && _targetType != "Anus"))
        {
            _tipCylOffTime = 0f;
            return false;
        }
        Vector3 targetPoint = _penisTarget.transform.TransformPoint(_targetOffset);
        Vector3 inward = OrificeInwardAxis(targetPoint);
        // penis length measured along its joints, so it does not shrink when the penis bends, plus the same 8cm for the glans
        // that the target distance uses
        _tipCylHeight = (_gen2.transform.position - _gen1.transform.position).magnitude + (_gen3.transform.position - _gen2.transform.position).magnitude + 0.08f;
        float bottom = _tipCylBottomJSON.val * 0.01f;
        float top = _tipCylTopJSON.val * 0.01f;
        _tipCylBase = targetPoint;
        _tipCylAxis = inward;
        _tipCylValid = true;

        _tipCylMidInside = PointInTaperedCylinder(_gen2.transform.position, targetPoint, inward, bottom, top, _tipCylHeight, out _tipCylMidDepth, out _tipCylMidOff);
        _tipCylTipInside = PointInTaperedCylinder(_gen3.transform.position, targetPoint, inward, bottom, top, _tipCylHeight, out _tipCylTipDepth, out _tipCylTipOff);

        if (!_tipCylMidInside || _tipCylTipInside)
        {
            _tipCylOffTime = 0f;
            return false;
        }
        _tipCylOffTime += Time.fixedDeltaTime;
        return _tipCylOffTime <= TipCylMaxOffTime;
    }

    // The resting pose's base rotation: centred between the thighs left-to-right, tilted from the chest direction (0 = towards
    // chest) out to the front (90) and down (180). False when the rest pose is off or the thighs cannot be found.
    protected bool TryGetRestBaseRotation(out Quaternion desired)
    {
        desired = Quaternion.identity;
        if (!_restPoseEnabledJSON.val || !FindThighControls()) return false;
        Vector3 bodyUp = _pelvis.transform.up;
        Vector3 thighAxis = Vector3.ProjectOnPlane(_lThighControl.transform.position - _rThighControl.transform.position, bodyUp);
        if (thighAxis.sqrMagnitude <= 0.000001f) return false;
        thighAxis.Normalize();
        Vector3 frontDir = Vector3.Cross(thighAxis, bodyUp);
        if (Vector3.Dot(frontDir, _pelvis.transform.forward) < 0f) frontDir = -frontDir;
        float tilt = _restAngleFromChestJSON.val * Mathf.Deg2Rad;
        Vector3 outDir = bodyUp * Mathf.Cos(tilt) + frontDir * Mathf.Sin(tilt);
        desired = Quaternion.LookRotation(outDir, bodyUp);
        return true;
    }

    // mid and tip held at a slight curve towards the chest, relative to the given base rotation
    protected void GetRestBendRotations(Quaternion restBaseRot, out Quaternion midRot, out Quaternion tipRot)
    {
        midRot = restBaseRot;
        tipRot = restBaseRot;
        Vector3 restFwd = restBaseRot * Vector3.forward;
        Vector3 chestDir = (_chest != null ? _chest.transform.position - _gen1.transform.position : _pelvis.transform.up);
        Vector3 bendAxis = Vector3.Cross(restFwd, chestDir);
        if (bendAxis.sqrMagnitude > 0.000001f)
        {
            bendAxis.Normalize();
            midRot = Quaternion.AngleAxis(_restBendAngleJSON.val * 0.5f, bendAxis) * restBaseRot;
            tipRot = Quaternion.AngleAxis(_restBendAngleJSON.val, bendAxis) * restBaseRot;
        }
    }

    // 1 when a hand is within "Hand At Rest Distance" of the base, easing down to 0 over "Hand Rest Ease-In Distance" beyond that.
    // The distance is measured across the body's horizontal plane (a disc around the base), so height does not matter.
    protected float HandRestWeight(float handDistanceFromBase)
    {
        float atRest = _handRestDistanceJSON.val * 0.01f;
        float easeIn = _handRestEaseInJSON.val * 0.01f;
        if (handDistanceFromBase <= atRest) return 1f;
        if (easeIn <= 0.0001f) return 0f;
        if (handDistanceFromBase >= atRest + easeIn) return 0f;
        return 1f - Mathf.SmoothStep(0f, 1f, (handDistanceFromBase - atRest) / easeIn);
    }

    // Looks up (once) the thigh controllers; false if the atom has none.
    protected bool FindThighControls()
    {
        if (_rThighControl == null) _rThighControl = containingAtom.freeControllers.FirstOrDefault(fc => fc.name == "rThighControl");
        if (_lThighControl == null) _lThighControl = containingAtom.freeControllers.FirstOrDefault(fc => fc.name == "lThighControl");
        return _rThighControl != null && _lThighControl != null;
    }

    // The base's natural position is remembered relative to the midpoint between the thigh controls (turned with the pelvis),
    // so when the thighs are dragged away the natural position moves with them straight away. Falls back to the pelvis.
    // A thigh control that has been linked/left far from its real thigh (seen: a metre away, below the floor) would make the
    // rest position swing about a very long lever arm, so the controls are only trusted while they are near the real thigh bodies.
    protected Rigidbody _rThighBody, _lThighBody;
    protected const float ThighControlMaxStray = 0.25f; // m
    protected Vector3 BaseRestFrameOrigin()
    {
        if (_rThighBody == null && containingAtom != null) _rThighBody = containingAtom.rigidbodies.FirstOrDefault(rb => rb.name == "rThigh");
        if (_lThighBody == null && containingAtom != null) _lThighBody = containingAtom.rigidbodies.FirstOrDefault(rb => rb.name == "lThigh");
        bool haveBodies = _rThighBody != null && _lThighBody != null;
        Vector3 bodyMid = haveBodies ? (_rThighBody.position + _lThighBody.position) * 0.5f : _pelvis.transform.position;
        if (!FindThighControls()) return bodyMid;
        Vector3 controlMid = (_rThighControl.transform.position + _lThighControl.transform.position) * 0.5f;
        // The choice between the controls and the real thighs is only made while no base alignment is going on. The rest
        // position is remembered relative to this origin, so swapping origins in the middle of an alignment would make the
        // base jump by the distance between the two.
        if (!_baseAlignActive) _restFrameOnControls = !haveBodies || (controlMid - bodyMid).magnitude <= ThighControlMaxStray;
        return _restFrameOnControls ? controlMid : bodyMid;
    }
    protected bool _restFrameOnControls = true;

    // Pushes a position, which lies in the plane with the given normal, further from the target until it is at least
    // minDistance away, moving only within that plane. Aligning may slide the base around the target but never closer to it.
    protected static Vector3 KeepDistanceInPlane(Vector3 position, Vector3 targetPoint, float minDistance, Vector3 planeNormal)
    {
        Vector3 fromTarget = position - targetPoint;
        if (fromTarget.magnitude >= minDistance) return position;

        Vector3 away = Vector3.ProjectOnPlane(fromTarget, planeNormal);
        if (away.sqrMagnitude < 0.000001f) return position;
        away.Normalize();

        // smallest t >= 0 with |fromTarget + away * t| == minDistance
        float b = Vector3.Dot(fromTarget, away);
        float c = fromTarget.sqrMagnitude - minDistance * minDistance;
        float t = -b + Mathf.Sqrt(Mathf.Max(0f, b * b - c));
        return position + away * Mathf.Max(0f, t);
    }

    // Hard cap: the base may never be more than "Base Max Distance From Natural Position" away from its natural rest position,
    // which is the point between the thigh controls it sits at when no target is being tracked.
    protected Vector3 CapNearRest(Vector3 position, Vector3 geomRest)
    {
        return geomRest + Vector3.ClampMagnitude(position - geomRest, _baseRestCapJSON.val * 0.01f);
    }

    // Single place that decides where Gen1 may be while tracking, used for both the target and the applied position.
    // Order matters: limits first, then the body plane, then the never-closer-to-target rule inside that plane, then the
    // sideways movement is clamped to the max-move slider for the current target (the floor above could otherwise push it
    // past that), then the raise towards the chest (exempt from the target rule), and the natural-position cap has the last word.
    protected Vector3 ConstrainTrackingPosition(Vector3 geomRest, Vector3 alignedWanted, Vector3 raiseWorld, bool hasTarget, Vector3 targetPoint, float maxMove)
    {
        Vector3 bodyForward = _pelvis.transform.forward;
        Vector3 pos = CapNearRest(alignedWanted, geomRest);
        pos = geomRest + Vector3.ProjectOnPlane(pos - geomRest, bodyForward);
        if (hasTarget) pos = KeepDistanceInPlane(pos, targetPoint, (geomRest - targetPoint).magnitude, bodyForward);
        pos = geomRest + Vector3.ClampMagnitude(pos - geomRest, maxMove);
        pos += Vector3.ProjectOnPlane(raiseWorld, bodyForward);
        return CapNearRest(pos, geomRest);
    }

    // The target's entry axis in world space: the line the base alignment lines the base up with, shown by the "Show Target" cylinder.
    protected Vector3 GetEntryAxis(Transform targetTransform, string targetType)
    {
        // the hand / foot rigidbody is the key the measured frames are stored under
        Rigidbody targetBody = targetTransform != null ? targetTransform.GetComponent<Rigidbody>() : null;
        if ((targetType == "rFoot" || targetType == "lFoot") && targetTransform != null)
        {
            // Feet don't use the foot's own orientation: the axis runs from the fixed point between this person's thighs to the
            // foot's target point, so it keeps pointing away from the person doing the targeting however the foot turns.
            Vector3 from;
            if (_rThighBody == null && containingAtom != null) _rThighBody = containingAtom.rigidbodies.FirstOrDefault(rb => rb.name == "rThigh");
            if (_lThighBody == null && containingAtom != null) _lThighBody = containingAtom.rigidbodies.FirstOrDefault(rb => rb.name == "lThigh");
            if (_rThighBody != null && _lThighBody != null) from = (_rThighBody.position + _lThighBody.position) * 0.5f;
            else if (_pelvis != null) from = _pelvis.transform.position;
            else return targetTransform.TransformDirection(GetEntryAxisLocal(targetType, targetBody));
            // Aim at the foot rigidbody's own position (the ankle): it does not move when the foot turns, unlike any point
            // placed in the foot's local space (the target point, the toe centre), which would swing the cylinder around.
            if (FindThighControls()) from = (_rThighControl.transform.position + _lThighControl.transform.position) * 0.5f;
            Vector3 dir = targetTransform.position - from;
            if (dir.sqrMagnitude > 0.000001f) return dir.normalized;
        }
        return targetTransform.TransformDirection(GetEntryAxisLocal(targetType, targetBody));
    }

    // Each target type has its own fixed entry axis, in the target's local space (the same axes the offset sliders use).
    // Best guesses taken from what the offset axes mean:
    //   Mouth:  Z, forward out of the mouth (X right, Y up towards nose)
    //   Vagina / Anus: Y, up into the vagina (X right, Z forward towards belly)
    //   Chest:  Z, towards and away from the chest
    //   Hands:  Z, towards the thumb, the axis a gripping hand wraps around (X fingers, Y back of hand)
    //   Feet:   Y, through the back of the foot (X towards knee, Z towards toes)
    //   Custom: Z
    // The axis a hand's rotation sliders start from: the measured line through its knuckle joints when "Auto Hand Rotation" is on
    // (and it can be measured), otherwise the hand's local Z.
    protected Vector3 HandBaseAxis(Component target)
    {
        if (_autoHandRotationJSON.val && target != null)
        {
            try
            {
                Vector3 line;
                if (TryGetAutoAxis(target, out line) && !float.IsNaN(line.x + line.y + line.z)) return line;
            }
            catch (Exception e)
            {
                if (!_gripErrorLogged) SuperController.LogError($"{nameof(PoleInTheHole)}.{nameof(TryGetAutoAxis)}: {e}");
                _gripErrorLogged = true;
            }
        }
        return Vector3.forward;
    }

    // Hands turn this axis by the "Hand Rotation" sliders (degrees about the hand's local X and Y; spinning the Z axis about itself
    // changes nothing, so there is no Z slider). Found in use: the left hand needs X negated and Y not negated, the reverse of a
    // plain mirror of the right hand.
    protected Vector3 GetEntryAxisLocal(string targetType, Component target)
    {
        switch (targetType)
        {
            case "Vagina":
            case "Anus":
            case "Chest":
                return Vector3.up;
            case "rFoot":
            case "lFoot":
                return Vector3.right;
            case "rHand":
                return Quaternion.Euler(_handRotationXJSON.val, _handRotationYJSON.val, 0f) * HandBaseAxis(target);
            case "lHand":
                return Quaternion.Euler(-_handRotationXJSON.val, _handRotationYJSON.val, 0f) * HandBaseAxis(target);
            default: // Mouth, Custom and VR hands
                return Vector3.forward;
        }
    }

    // Moves the penis base within the body's plane (along the body and left/right, never front/back) so the target ends up
    // more in line with it, plus the optional vagina raise towards the chest. Movement is limited by the max-move sliders, the
    // thigh limits and the never-closer-to-target rule, and eases back to the rest position when there is no target.
    // Only runs when Penis Base Position Control is on.
    protected void UpdateBaseAlignment(bool hasTarget, Transform targetTransform, Vector3 targetPoint)
    {
        // base alignment only runs when position control is on; otherwise hand the base straight back
        if (!_penisBasePositionControlJSON.val)
        {
            if (_baseAlignActive)
            {
                _baseAlignActive = false;
                _baseAlignOffsetLocal = Vector3.zero;
                _baseRaiseOffsetLocal = Vector3.zero;
                _smoothedDesiredLocal = Vector3.zero;
                _penisBase.transform.position = BaseRestFrameOrigin() + _pelvis.transform.TransformVector(_baseRestLocal);
                _penisBase.currentPositionState = _baseAlignPrevState;
            }
            return;
        }

        // mouth has its own limit; hands, feet and the custom target share a second one; vagina, anus and chest use the main one
        float maxMoveCm = _baseAlignMaxJSON.val;
        if (hasTarget && _targetType != null)
        {
            if (_targetType == "Mouth") maxMoveCm = _baseAlignMaxMouthJSON.val;
            else if (_targetType == "Custom" || _targetType.EndsWith("Hand") || _targetType.EndsWith("Foot")) maxMoveCm = _baseAlignMaxHandFootCustomJSON.val;
        }
        float maxMove = maxMoveCm * 0.01f;
        if (!_baseAlignActive)
        {
            // no alignment going on: the base position is off so the base sits at its rest position
            if (_penisBase.currentPositionState != FreeControllerV3.PositionState.Off) _penisBase.currentPositionState = FreeControllerV3.PositionState.Off;
            Vector3 frameOrigin = BaseRestFrameOrigin();
            _baseRestLocal = _pelvis.transform.InverseTransformVector(_penisBase.transform.position - frameOrigin);
            _gen1RestLocal = _pelvis.transform.InverseTransformVector(_gen1.transform.position - frameOrigin);
            if (maxMove <= 0f && !(hasTarget && _vaginaRaiseEnabledJSON.val && _targetType == "Vagina" && _vaginaRaiseJSON.val > 0f)) return;
        }

        // restPos is where the base controller rests (what gets steered); geomRest is where Gen1, the real geometry, rests.
        // All the alignment maths uses geomRest; the same offset is then applied to the controller.
        Vector3 restFrameOrigin = BaseRestFrameOrigin();
        Vector3 restPos = restFrameOrigin + _pelvis.transform.TransformVector(_baseRestLocal);
        Vector3 geomRest = restFrameOrigin + _pelvis.transform.TransformVector(_gen1RestLocal);
        Vector3 desiredLocal = Vector3.zero;
        Vector3 desiredRaiseLocal = Vector3.zero;
        if (hasTarget && _vaginaRaiseEnabledJSON.val && _targetType == "Vagina" && _vaginaRaiseJSON.val > 0f)
        {
            // lift the base towards the chest while targeting a vagina
            Vector3 chestDir = _chest != null ? _chest.transform.position - geomRest : _pelvis.transform.up;
            desiredRaiseLocal = _pelvis.transform.InverseTransformVector(chestDir.normalized * (_vaginaRaiseJSON.val * 0.01f));
        }
        if (hasTarget && maxMove > 0f)
        {
            // line up with the target's own entry axis (a fixed axis for each target type)
            Vector3 toTarget = targetPoint - geomRest;
            Vector3 entryAxis = GetEntryAxis(targetTransform, _targetType);
            Vector3 lateral = Vector3.ProjectOnPlane(toTarget, entryAxis);
            Vector3 desiredWorld = Vector3.ClampMagnitude(lateral, maxMove);
            desiredWorld = ConstrainTrackingPosition(geomRest, geomRest + desiredWorld, Vector3.zero, true, targetPoint, maxMove) - geomRest;
            desiredLocal = _pelvis.transform.InverseTransformVector(desiredWorld);
        }
        float moveStep = _baseAlignSpeedJSON.val * 0.01f * Time.fixedDeltaTime;
        // ease the wanted offset (about 0.1s) so tiny movements of the target don't make the base wiggle
        _smoothedDesiredLocal = Vector3.Lerp(_smoothedDesiredLocal, desiredLocal, 1f - Mathf.Exp(-Time.fixedDeltaTime * 10f));
        _baseAlignOffsetLocal = Vector3.MoveTowards(_baseAlignOffsetLocal, _smoothedDesiredLocal, moveStep);
        _baseRaiseOffsetLocal = Vector3.MoveTowards(_baseRaiseOffsetLocal, desiredRaiseLocal, moveStep);

        if (_baseAlignOffsetLocal.sqrMagnitude > 0.0000001f || _baseRaiseOffsetLocal.sqrMagnitude > 0.0000001f)
        {
            if (!_baseAlignActive)
            {
                _baseAlignActive = true;
                _baseAlignPrevState = _penisBase.currentPositionState;
            }
            if (_penisBase.currentPositionState != FreeControllerV3.PositionState.On) _penisBase.currentPositionState = FreeControllerV3.PositionState.On;
            Vector3 finalPos = ConstrainTrackingPosition(geomRest,
                geomRest + _pelvis.transform.TransformVector(_baseAlignOffsetLocal),
                _pelvis.transform.TransformVector(_baseRaiseOffsetLocal), hasTarget, targetPoint, maxMove);
            // the controller moves by the same amount Gen1 is allowed to move
            _penisBase.transform.position = restPos + (finalPos - geomRest);
        }
        else if (_baseAlignActive)
        {
            _baseAlignActive = false;
            _baseAlignOffsetLocal = Vector3.zero;
            _baseRaiseOffsetLocal = Vector3.zero;
            _smoothedDesiredLocal = Vector3.zero;
            _penisBase.transform.position = restPos;
            _penisBase.currentPositionState = FreeControllerV3.PositionState.Off;
        }
    }

    // Bending the penis shortens how far it reaches. A bow whose control point sits `bow` x chord off the chord makes the curve
    // UnitCurveLength(bow) times longer than the chord, and a penis of length `reach` shaped like that curve only gets
    // reach / UnitCurveLength(bow) along the line to the target. So the bow is limited so the tip still reaches the target.
    // That limit falls to zero as the target gets to the full reach (only a straight penis gets there), which on its own made
    // the bend straighten out at that distance and bend back in beyond it. Instead, once the limit starts to bind the bow is
    // held at the value it had there until the target is out of reach, then it fades up to the wanted bow by 1.5 x reach, so
    // the bow only ever grows as the target moves away.
    // fullBow is the bow before the distance falloff (bend x curl x side weight); penisLength is what the falloff is measured in.
    protected float BowForReach(float targetDist, float reach, float penisLength, float fullBow)
    {
        float wanted = fullBow * BendFalloff(targetDist, penisLength);
        if (reach <= 0.0001f || targetDist <= 0.0001f || penisLength <= 0.0001f || fullBow <= 0f) return wanted;
        if (wanted <= MaxBowForReach(targetDist, reach, fullBow)) return wanted; // short of the point where the limit binds
        // find the distance where the wanted bow meets the limit (wanted grows with distance, the limit shrinks)
        float low = penisLength * 0.5f, high = targetDist;
        for (int i = 0; i < 14; i++)
        {
            float mid = (low + high) * 0.5f;
            if (fullBow * BendFalloff(mid, penisLength) <= MaxBowForReach(mid, reach, fullBow)) low = mid; else high = mid;
        }
        float held = fullBow * BendFalloff(low, penisLength);
        return Mathf.Lerp(held, wanted, Mathf.Clamp01((targetDist - reach) / (reach * 0.5f)));
    }

    protected static float BendFalloff(float targetDist, float penisLength)
    {
        return Mathf.Clamp01((targetDist - penisLength * 0.5f) / penisLength);
    }

    // the biggest bow (up to upperBow) whose curve is no longer than the penis can absorb at this target distance
    protected float MaxBowForReach(float targetDist, float reach, float upperBow)
    {
        float maxLengthRatio = reach / targetDist; // how much longer than the chord the curve may be
        if (maxLengthRatio <= 1f) return 0f;
        if (UnitCurveLength(upperBow) <= maxLengthRatio) return upperBow;
        float low = 0f, high = upperBow; // the curve only gets longer as the bow grows
        for (int i = 0; i < 12; i++)
        {
            float mid = (low + high) * 0.5f;
            if (UnitCurveLength(mid) <= maxLengthRatio) low = mid; else high = mid;
        }
        return low;
    }

    protected float UnitCurveLength(float bow)
    {
        return CurveLength(Vector3.zero, new Vector3(0.5f, bow, 0f), new Vector3(1f, 0f, 0f));
    }

    // length of a quadratic bezier, measured along the same 24 segments CurvePointAtArc walks
    protected float CurveLength(Vector3 p0, Vector3 p1, Vector3 p2)
    {
        const int segments = 24;
        Vector3 prev = p0;
        float length = 0f;
        for (int i = 1; i <= segments; i++)
        {
            float t = i / (float)segments;
            float u = 1f - t;
            Vector3 point = u * u * p0 + 2f * u * t * p1 + t * t * p2;
            length += (point - prev).magnitude;
            prev = point;
        }
        return length;
    }

    // point on a quadratic bezier at the given arc length from its start; past the end it carries on along the end tangent
    protected Vector3 CurvePointAtArc(Vector3 p0, Vector3 p1, Vector3 p2, float arc)
    {
        const int segments = 24;
        Vector3 prev = p0;
        float accumulated = 0f;
        for (int i = 1; i <= segments; i++)
        {
            float t = i / (float)segments;
            float u = 1f - t;
            Vector3 point = u * u * p0 + 2f * u * t * p1 + t * t * p2;
            float segLen = (point - prev).magnitude;
            if (accumulated + segLen >= arc && segLen > 0.000001f)
                return Vector3.Lerp(prev, point, (arc - accumulated) / segLen);
            accumulated += segLen;
            prev = point;
        }
        Vector3 endTangent = p2 - p1;
        if (endTangent.sqrMagnitude < 0.000001f) endTangent = p2 - p0;
        return p2 + endTangent.normalized * (arc - accumulated);
    }

    // FixedUpdate is called with each physics simulation frame by Unity
    void FixedUpdate()
    {
        if (!isSceneLoaded || _penisBase == null || _penisMid == null || _penisTip == null || _gen1 == null || _gen2 == null || _gen3 == null || _pelvis == null)
        {
            return;
        }
        try
        {
            syncPenisTarget();
            _curveActive = false; // set again below when the target curve bend is applied

            // reset detections which might have been turned of by pop out prevention previously
            _gen1.detectCollisions = true;
            _gen2.detectCollisions = true;
            _gen3.detectCollisions = true;

            // run before the early return below so the base can always return to its original position
            bool lookAtTarget = _penisTarget != null && (_targetAtom != containingAtom || _targetType.EndsWith("Hand") || _targetType == "Mouth");
            UpdateBaseAlignment(lookAtTarget && _adaptationRateJSON.val > 0f, lookAtTarget ? _penisTarget.transform : null, lookAtTarget ? _penisTarget.transform.TransformPoint(_targetOffset) : Vector3.zero);

            SetEffectiveRate(_adaptationRateJSON.val);

            if (_adaptationRateJSON.val == 0f)
            {
                return;
            }

            if (!_penisBaseRotationControlJSON.val)
            {
                // rotation not controlled by plugin: leave the controllers alone
            }
            else if (_penisTarget == null)
            {
                bool restAligned = false;
                if (_restPoseEnabledJSON.val)
                {
                    Quaternion desired;
                    if (TryGetRestBaseRotation(out desired))
                    {
                        float restFac = _adaptationRateJSON.val < 100f ? 1f - Mathf.Pow(1f - _adaptationRateJSON.val * 0.01f, Time.fixedDeltaTime) : 1f;
                        if(_penisBase.currentRotationState != FreeControllerV3.RotationState.On) _penisBase.currentRotationState = FreeControllerV3.RotationState.On;
                        _penisBase.transform.rotation = Quaternion.Slerp(_penisBase.transform.rotation, desired, restFac);
                        restAligned = true;
                    }
                }
                if (!restAligned && _penisBase.currentRotationState != FreeControllerV3.RotationState.Off) _penisBase.currentRotationState = FreeControllerV3.RotationState.Off;
                if (_restPoseEnabledJSON.val && (_restBendAngleJSON.val != 0f || restAligned))
                {
                    // hold mid and tip at a slight upward curve relative to the base
                    if(_penisMid.currentRotationState != FreeControllerV3.RotationState.On) _penisMid.currentRotationState = FreeControllerV3.RotationState.On;
                    if(_penisTip.currentRotationState != FreeControllerV3.RotationState.On) _penisTip.currentRotationState = FreeControllerV3.RotationState.On;
                    Quaternion restBaseRot = restAligned ? _penisBase.transform.rotation : _gen1.transform.rotation;
                    Quaternion restMidRot, restTipRot;
                    GetRestBendRotations(restBaseRot, out restMidRot, out restTipRot);
                    _penisMid.transform.rotation = restMidRot;
                    _penisTip.transform.rotation = restTipRot;
                }
                else
                {
                    if(_penisMid.currentRotationState != FreeControllerV3.RotationState.Off) _penisMid.currentRotationState = FreeControllerV3.RotationState.Off;
                    if(_penisTip.currentRotationState != FreeControllerV3.RotationState.Off) _penisTip.currentRotationState = FreeControllerV3.RotationState.Off;
                }
            }
            else if (_isInsideTarget && _relaxWhenInsideJSON.val)
            {
                if (!(_targetType.EndsWith("Hand") || _targetType == "Custom" || _targetType.EndsWith("Chest")))
                {
                    if(_penisBase.currentRotationState != FreeControllerV3.RotationState.Comply) _penisBase.currentRotationState = FreeControllerV3.RotationState.Comply;
                    if(_penisMid.currentRotationState != FreeControllerV3.RotationState.Off) _penisMid.currentRotationState = FreeControllerV3.RotationState.Off;
                    if(_penisTip.currentRotationState != FreeControllerV3.RotationState.Off) _penisTip.currentRotationState = FreeControllerV3.RotationState.Off;
                }
                else
                {
                    if(_penisBase.currentRotationState != FreeControllerV3.RotationState.On) _penisBase.currentRotationState = FreeControllerV3.RotationState.On;
                    if(_penisMid.currentRotationState != FreeControllerV3.RotationState.On) _penisMid.currentRotationState = FreeControllerV3.RotationState.On;
                    if(_penisTip.currentRotationState != FreeControllerV3.RotationState.Comply) _penisTip.currentRotationState = FreeControllerV3.RotationState.Comply;
                }
            }
            else
            {
                if(_penisBase.currentRotationState != FreeControllerV3.RotationState.On) _penisBase.currentRotationState = FreeControllerV3.RotationState.On;
                if(_penisMid.currentRotationState != FreeControllerV3.RotationState.On) _penisMid.currentRotationState = FreeControllerV3.RotationState.On;
                if(_penisTip.currentRotationState != FreeControllerV3.RotationState.Comply) _penisTip.currentRotationState = FreeControllerV3.RotationState.Comply;
            }

            if (lookAtTarget)
            {

                // apply transform to base
                Quaternion oldRotation = _penisBase.transform.rotation;
                Quaternion oldMidRotation = _penisMid.transform.rotation;
                Quaternion oldTipRotation = _penisTip.transform.rotation;
                Vector3 targetPoint = _penisTarget.transform.TransformPoint(_targetOffset);
                // distance from the base to the real target point (the entrance), before the vagina / anus aim point is moved below
                float entranceDist = (targetPoint - _gen1.transform.position).magnitude;
                // Vagina and anus only: the target point is the entrance, and once the penis is going in the base ends up next to
                // it (or level with it), so aiming at the entrance itself made the penis bend back on itself to point at it.
                // Instead the aim point slides up the entry axis, into the body, by however much of the penis is past the entrance:
                // still the entrance while the tip has not reached it, and straight up the axis once the base is at the entrance.
                _orificeAimDepth = 0f;
                if (_targetType == "Vagina" || _targetType == "Anus")
                {
                    float reach = (_gen2.transform.position - _gen1.transform.position).magnitude + (_gen3.transform.position - _gen2.transform.position).magnitude * 1.5f;
                    _orificeAimDepth = Mathf.Clamp(reach - entranceDist, 0f, reach);
                    if (_orificeAimDepth > 0f) targetPoint += OrificeInwardAxis(targetPoint) * _orificeAimDepth;
                }
                _orificeAimPoint = targetPoint;
                // aim from where the geometry (Gen1) is; the base controller is what gets rotated
                Vector3 aimDir = targetPoint - _gen1.transform.position;
                if (aimDir.sqrMagnitude > 0.000001f) _penisBase.transform.rotation = Quaternion.LookRotation(aimDir, _pelvis.transform.up);

                // curved path: quadratic bezier from base to target, bent towards the chest, straightening as the target gets close
                Quaternion midCurveRot = _penisBase.transform.rotation;
                Quaternion tipCurveRot = _penisBase.transform.rotation;
                if (_targetBendJSON.val > 0f)
                {
                    Vector3 pathStart = _gen1.transform.position;
                    Vector3 pathDir = targetPoint - pathStart;
                    float pathDist = pathDir.magnitude;
                    float penisLength = (_gen3.transform.position - _gen1.transform.position).magnitude;
                    Vector3 chestDir = (_chest != null ? _chest.transform.position - pathStart : _pelvis.transform.up);
                    Vector3 bendDir = Vector3.ProjectOnPlane(chestDir, pathDir);
                    if (pathDist > 0.0001f && penisLength > 0.0001f && bendDir.sqrMagnitude > 0.000001f)
                    {
                        // The tip curls towards the side of the body the target is on: towards the chest when the target is up the body
                        // (offset away from the chest, like the rest bend), the opposite way when it is down towards the knees.
                        // curl fades through zero when the target is level with the base so the bend never flips suddenly.
                        float curl = Mathf.Clamp(Vector3.Dot(pathDir / pathDist, _pelvis.transform.up) * 3f, -1f, 1f);
                        // the owner's own hands and mouth always bend up towards the chest, never the other way
                        bool forcedSide = _targetAtom == containingAtom && (_targetType.EndsWith("Hand") || _targetType == "Mouth");
                        if (forcedSide) curl = 1f;
                        // weight fades out as the path lines up with the chest direction, where the sideways direction becomes undefined
                        float sideWeight = Mathf.Clamp01(bendDir.magnitude / chestDir.magnitude * 2f);
                        // the curve can run on past the target along the straight line, so the whole penis, tip included, follows it into the target
                        Vector3 curveEnd = _extendCurveJSON.val ? targetPoint + (pathDir / pathDist) * (_curveExtensionJSON.val * 0.01f) : targetPoint;
                        float curveDist = (curveEnd - pathStart).magnitude;
                        float midArc = (_gen2.transform.position - _gen1.transform.position).magnitude;
                        float tipBoneLength = (_gen3.transform.position - _gen2.transform.position).magnitude;
                        float boneTotal = midArc + tipBoneLength * 1.5f; // the tip bone is longer than gen3 to gen2: the glans past the joint is about half again
                        // how far the control point sits off the chord, as a fraction of the chord: the bend straightens as the target gets
                        // close (BendFalloff) and is limited so the bent penis still reaches the target (BowForReach)
                        // the distance to the entrance decides the bend (the same as pathDist except for a vagina / anus whose aim
                        // point has moved up the entry axis), so the penis still straightens as it goes in
                        float cappedBow = BowForReach(entranceDist, boneTotal, penisLength, _targetBendJSON.val * Mathf.Abs(curl * sideWeight));
                        Vector3 controlPoint = (pathStart + curveEnd) * 0.5f - bendDir.normalized * (curveDist * (curl < 0f ? -cappedBow : cappedBow));
                        _curveActive = cappedBow > 0.001f;
                        _curveForcedSide = forcedSide;
                        _curveP0 = pathStart;
                        _curveP1 = controlPoint;
                        _curveP2 = curveEnd;
                        Vector3 up = _pelvis.transform.up;
                        // Every bone lies along the curve, so the penis takes one smooth bend. The whole curve, base to curve end, is
                        // shared out between the bones in proportion to their lengths: the base bone takes the first stretch, the mid
                        // bone the next and the tip bone the last, ending on the curve end. The directions are the chords of those
                        // stretches. (Measuring the bones along the curve in real length only used its first penis-length, which
                        // left the tip pointing along the early, bowed part of a long curve and nowhere near the target. Bending
                        // the mid bone back to put the tip on the straight line before that made the bow overshoot and kink.)
                        float curveLength = CurveLength(pathStart, controlPoint, curveEnd);
                        float arcPerBoneLength = boneTotal > 0.0001f ? curveLength / boneTotal : 1f;
                        Vector3 joint1 = CurvePointAtArc(pathStart, controlPoint, curveEnd, midArc * arcPerBoneLength);
                        Vector3 joint2 = CurvePointAtArc(pathStart, controlPoint, curveEnd, (midArc + tipBoneLength) * arcPerBoneLength);
                        Vector3 joint3 = curveEnd;
                        Vector3 baseDir = joint1 - pathStart;
                        Vector3 midDir = joint2 - joint1;
                        Vector3 tipDir = joint3 - joint2;
                        if (baseDir.sqrMagnitude < 0.0000001f) baseDir = pathDir;
                        if (midDir.sqrMagnitude < 0.0000001f) midDir = baseDir;
                        if (tipDir.sqrMagnitude < 0.0000001f) tipDir = midDir;
                        _penisBase.transform.rotation = Quaternion.LookRotation(baseDir, up);
                        midCurveRot = Quaternion.LookRotation(midDir, up);
                        tipCurveRot = Quaternion.LookRotation(tipDir, up);
                    }
                }

                // limit overall rotation (away from the body's forward direction) and the bend between bones
                // the limit depends on the target: vagina, anus and mouth have their own, everything else uses the hand/feet one
                bool orificeTarget = _targetType == "Vagina" || _targetType == "Anus" || _targetType == "Mouth";
                float maxAngle = orificeTarget ? _maxPenisAngleOrificeJSON.val : _maxPenisAngleJSON.val;
                _penisBase.transform.rotation = Quaternion.RotateTowards(_pelvis.transform.rotation, _penisBase.transform.rotation, maxAngle);
                midCurveRot = Quaternion.RotateTowards(_penisBase.transform.rotation, midCurveRot, maxAngle);
                tipCurveRot = Quaternion.RotateTowards(midCurveRot, tipCurveRot, maxAngle);

                // hands and feet: the closer the hand / foot is to the base the more the penis eases back into the resting pose,
                // pointing up at the chest once it is right next to the base
                if ((_targetType.EndsWith("Hand") || _targetType.EndsWith("Foot")) && _restPoseEnabledJSON.val && _handRestEnabledJSON.val)
                {
                    // a flat disc around the base: only the distance across the body's horizontal plane counts, not the hand's height
                    float restWeight = HandRestWeight(Vector3.ProjectOnPlane(targetPoint - _gen1.transform.position, _pelvis.transform.up).magnitude);
                    // the minimum tracking keeps that share of the hand tracking no matter how close the hand is: 100% = same as ease off
                    restWeight *= 1f - _handRestEaseMinJSON.val * 0.01f;
                    if (restWeight > 0f)
                    {
                        Quaternion restBaseRot;
                        if (!TryGetRestBaseRotation(out restBaseRot)) restBaseRot = _gen1.transform.rotation;
                        Quaternion restMidRot, restTipRot;
                        GetRestBendRotations(restBaseRot, out restMidRot, out restTipRot);
                        _penisBase.transform.rotation = Quaternion.Slerp(_penisBase.transform.rotation, restBaseRot, restWeight);
                        midCurveRot = Quaternion.Slerp(midCurveRot, restMidRot, restWeight);
                        tipCurveRot = Quaternion.Slerp(tipCurveRot, restTipRot, restWeight);
                    }
                }

                // avoid pop out
                popOutDetected = DetectPopOut();
                // mid inside the vagina / anus but the tip is not: same cure as a pop out, for as long as the tip is outside the cylinder
                _tipCylCorrecting = DetectTipOutOfCylinder();
                bool snapBack = popOutDetected || _tipCylCorrecting;
                if (snapBack)
                {
                    // will be set back to true in next fixed update, unless the pop out is still being held
                    _gen1.detectCollisions = false;
                    _gen2.detectCollisions = false;
                    _gen3.detectCollisions = false;
                }

                // apply adaptation rate
                float midTipLerpFac = 0f;
                // with "Full Adaptation Rate When Inside" the rate is 100 (no easing) once the geometry says inside (the green and
                // yellow states of "Show Inside State"), whether or not the trigger is active yet; otherwise the slider
                // (and dynamic adaptation) apply as usual
                SetEffectiveRate(100f);
                if (!(_fullRateWithTargetJSON.val && _shouldBeInsideTarget) && !snapBack)
                {
                    adaptationRate = _adaptationRateJSON.val;
                    if (_dynamicAdaptionRateJSON.val && _minRetargetDistanceJSON.val < _minTargetDistanceJSON.val && !_isInsideTarget)
                    {
                        minTargetDistance = _minTargetDistanceJSON.val * 0.01f;
                        minRetargetDistance = _minRetargetDistanceJSON.val * 0.01f;
                        distanceFac = Mathf.Clamp((_targetDistance - minRetargetDistance) / (minTargetDistance - minRetargetDistance), 0f, 1f);
                        adaptationRate *= 1f - distanceFac*distanceFac;
                    }
                    SetEffectiveRate(adaptationRate);
                    if (adaptationRate < 100f)
                    {
                        // exponential ease
                        lerpFac = Mathf.Pow(1f - adaptationRate*0.01f, Time.fixedDeltaTime);
                        _penisBase.transform.rotation = Quaternion.Lerp(_penisBase.transform.rotation, oldRotation, lerpFac);
                        midTipLerpFac = lerpFac;
                    }
                }
                if (_penisBaseRotationControlJSON.val)
                {
                    // apply transform from base to other penis parts
                    _penisMid.transform.rotation = Quaternion.Lerp(midCurveRot, oldMidRotation, midTipLerpFac);
                    _penisTip.transform.rotation = Quaternion.Lerp(tipCurveRot, oldTipRotation, midTipLerpFac);
                }
            }
            else
            {
                popOutDetected = false;
                ResetPopOut();
                _tipCylCorrecting = false;
                _tipCylValid = false;
                _tipCylMidInside = false;
                _tipCylTipInside = true;
                _tipCylOffTime = 0f;
            }

            SmoothRestTrackTransition(lookAtTarget);

            // apply tip force
            if (_penisTarget != null && _tipForceJSON.val > 0 && !_isInsideTarget)
            {
                // towards the target point (the target's origin plus its offset), the same point everything else aims at
                forceVec = (_penisTarget.transform.TransformPoint(_targetOffset) - _penisTip.transform.position).normalized;
                // angularFalloff -> smaller force, if tip direction is already aligned with target or even behind it
                angularFalloff = 1f - Mathf.Abs(Vector3.Dot(forceVec, _penisTip.transform.forward));
                forceIntesity = _tipForceJSON.val;
                forceIntesity *= angularFalloff;
                _gen3.AddForce(forceVec * forceIntesity, ForceMode.VelocityChange);

                torqueVec = Vector3.Cross(_penisTip.transform.forward, forceVec);
                torqueIntensity = _tipForceJSON.val;
                torqueIntensity *= angularFalloff;
                _gen3.AddTorque(torqueVec * torqueIntensity, ForceMode.Force);
            }

            if (Selector != null )
            {
                if(_foreskinPullEnabledJSON.val && morphs_got)
                {
                    if ( _foreskinMorpheChooser.val == "HOODIE")
                    {
                        Frsk_Globe.morphValue = 0f;
                        Hoodie.morphValue = Hoodie_AmountJson.val;
                        Hoodie_thin.morphValue = 0f;
                        Hoodie_Fold_Rem_Base.morphValue = Hoodie_Fold_Rem_and_jar_Base_AmountJson.val;
                        Hoodie_Fold_Rem_JaR.morphValue = 0f;
                    }
                    else if ( _foreskinMorpheChooser.val == "HOODIE_THIN")
                    {
                        Frsk_Globe.morphValue = 0f;
                        Hoodie.morphValue = 0f;
                        Hoodie_thin.morphValue = Hoodie_AmountJson.val;
                        Hoodie_Fold_Rem_Base.morphValue = Hoodie_Fold_Rem_and_jar_Base_AmountJson.val;
                        Hoodie_Fold_Rem_JaR.morphValue = 0f;
                    } else if (_foreskinMorpheChooser.val == CustomMorphChoice) {
                        Frsk_Globe.morphValue = 0f;
                        Hoodie.morphValue = 0f;
                        Hoodie_thin.morphValue = 0f;
                        Hoodie_Fold_Rem_Base.morphValue = 0f;
                        Hoodie_Fold_Rem_JaR.morphValue = 0f;
                    } else {
                        Frsk_Globe.morphValue = Frsk_Globe_AmountJson.val;
                        Hoodie.morphValue = 0f;
                        Hoodie_thin.morphValue = 0f;
                        Hoodie_Fold_Rem_Base.morphValue = 0f;
                        Hoodie_Fold_Rem_JaR.morphValue = 0f;
                    }
                    if (_foreskinTarget != null)
                    {
                        if ( _foreskintargetType == "Vagina" || _foreskintargetType == "Anus")
                        {
                            A=_targetTipToBaseDistance + _foreskinPullVagAnusFromBaseOffsetJSON.val - _foreskinPullMinAmountJSON.val;
                            B=_targetTipToBaseDistance + _foreskinPullVagAnusFromBaseOffsetJSON.val + _foreskinPullMaxAmountJSON.val;
                        }
                        else if ( _foreskintargetType == "Mouth" )
                        {
                            A=_targetTipToBaseDistance + _foreskinPullMouthFromBaseOffsetJSON.val - _foreskinPullMinAmountJSON.val;
                            B=_targetTipToBaseDistance + _foreskinPullMouthFromBaseOffsetJSON.val + _foreskinPullMaxAmountJSON.val;
                        }
                        else if ( _foreskintargetType == "Chest" )
                        {
                            A=_targetTipToBaseDistance + _foreskinPullChestFromBaseOffsetJSON.val - _foreskinPullMinAmountJSON.val;
                            B=_targetTipToBaseDistance + _foreskinPullChestFromBaseOffsetJSON.val + _foreskinPullMaxAmountJSON.val;
                        }
                        else
                        {
                            A = _targetTipToBaseDistance + _foreskinPullHandFromBaseOffsetJSON.val - _foreskinPullMinAmountJSON.val;
                            B = _targetTipToBaseDistance + _foreskinPullHandFromBaseOffsetJSON.val + _foreskinPullMaxAmountJSON.val;
                        }
                        //Rescale foreskin amounts to between 0 and 1
                        C=0f;
                        D=1f;
                        float pullRange = Mathf.Max(B - A, 0.0001f); // both pull sliders can be 0, which would divide by zero
                        float pullT = (_foreSkinTargetFromBaseDistance-A)/pullRange;
                        foreskin_amount = pullT * (D-C) + C;
                        foreskin_amount_negative = pullT * (-1-C) + C;
                        foreskin_amount_2x = pullT * (D*2-C) + C;
                        foreskin_Penis_Skin3_amount = pullT * (-0.4f-_Penis_Skin3AmountJSON.val) + _Penis_Skin3AmountJSON.val;
                        foreskin_hoodie_amount = pullT * (0f-_Penis_Skin3AmountJSON.val) + _Penis_Skin3AmountJSON.val;

                        if (_foreskinMorpheChooser.val == CustomMorphChoice)
                        {
                            Hoodie_Retracted.morphValue = 0f;
                            Hoodie_Retracted_More.morphValue = 0f;
                            Frsk_Scale_Point.morphValue = 0f;
                            GI_big.morphValue = 0f;
                            GI_small.morphValue = 0f;
                            PBMFS01.morphValue = 0f;
                            Penis_Skin3.morphValue = 0f;
                            DAZMorph custom = GetCustomMorph();
                            if (custom != null)
                            {
                                custom.morphValue = Mathf.Lerp(custom.morphValue, Mathf.Clamp01(foreskin_amount) * _foreskinCustomAmountJSON.val, _morphSpeedJSON.val * Time.deltaTime);
                            }
                        }
                        else if(_foreskinMorpheChooser.val == "HOODIE" || _foreskinMorpheChooser.val == "HOODIE_THIN")
                        {
                            Hoodie_Retracted.morphValue =  Mathf.Lerp(Hoodie_Retracted.morphValue, Mathf.Clamp(foreskin_hoodie_amount, 0f, Hoodie_Retracted_AmountJson.val), _morphSpeedJSON.val * Time.deltaTime);
                            Hoodie_Retracted_More.morphValue =  Mathf.Lerp(Hoodie_Retracted_More.morphValue, Mathf.Clamp(foreskin_hoodie_amount - Hoodie_Retracted_delay_AmountJson.val, 0f, Hoodie_Retracted_More_AmountJson.val), _morphSpeedJSON.val * Time.deltaTime);
                            Frsk_Scale_Point.morphValue = 0f;
                            GI_big.morphValue = 0f;
                            GI_small.morphValue = 0f;
                            PBMFS01.morphValue = 0f;
                            Penis_Skin3.morphValue = 0f;
                        }
                        else
                        {

                            Frsk_Scale_Point.morphValue = Mathf.Lerp(Frsk_Scale_Point.morphValue, Mathf.Clamp(foreskin_hoodie_amount, 0f, Frsk_Scale_Point_AmountJson.val), _morphSpeedJSON.val * Time.deltaTime);
                            GI_big.morphValue =  Mathf.Lerp(GI_big.morphValue, Mathf.Clamp(foreskin_amount_negative, GI_big_AmountJson.val, 0f), _morphSpeedJSON.val * Time.deltaTime);
                            GI_small.morphValue = Mathf.Lerp(GI_small.morphValue, Mathf.Clamp(foreskin_amount_2x, 0f, GI_small_AmountJson.val), _morphSpeedJSON.val * Time.deltaTime);
                            PBMFS01.morphValue = Mathf.Lerp(PBMFS01.morphValue, Mathf.Clamp(foreskin_amount, 0f, PBMFS01_AmountJson.val), _morphSpeedJSON.val * Time.deltaTime);
                            Penis_Skin3.morphValue = Mathf.Lerp(Penis_Skin3.morphValue, Mathf.Clamp(foreskin_Penis_Skin3_amount, -0.4f, _Penis_Skin3AmountJSON.val), _morphSpeedJSON.val * Time.deltaTime);
                            Hoodie_Retracted.morphValue = 0f;
                            Hoodie_Retracted_More.morphValue = 0f;
                        }

                        for (int i = 0; i < _alternateMorphs.Count; i++)
                        {
                            DAZMorph alt = _alternateMorphs[i];
                            if (_alternateMorphNames[i] == _foreskinMorpheChooser.val)
                            {
                                alt.morphValue = Mathf.Lerp(alt.morphValue, Mathf.Clamp(foreskin_amount, 0f, 1f), _morphSpeedJSON.val * Time.deltaTime);
                            }
                            else
                            {
                                alt.morphValue = 0f;
                            }
                        }
                    }
                    else
                    {
                        if (_foreskinMorpheChooser.val == CustomMorphChoice)
                        {
                            Hoodie_Retracted.morphValue = 0f;
                            Hoodie_Retracted_More.morphValue = 0f;
                            Frsk_Scale_Point.morphValue = 0f;
                            GI_big.morphValue = 0f;
                            GI_small.morphValue = 0f;
                            PBMFS01.morphValue = 0f;
                            Penis_Skin3.morphValue = 0f;
                            DAZMorph custom = GetCustomMorph();
                            if (custom != null) custom.morphValue = Mathf.MoveTowards(custom.morphValue, _foreskinCustomAmountJSON.val, 0.01f);
                        }
                        else if(_foreskinMorpheChooser.val == "HOODIE" || _foreskinMorpheChooser.val == "HOODIE_THIN")
                        {
                            Hoodie_Retracted.morphValue = Mathf.Max(0f, Hoodie_Retracted.morphValue - 0.01f);
                            Hoodie_Retracted_More.morphValue = Mathf.Max(0f, Hoodie_Retracted_More.morphValue - 0.01f);
                            Frsk_Scale_Point.morphValue = 0f;
                            GI_big.morphValue = 0f;
                            GI_small.morphValue = 0f;
                            PBMFS01.morphValue = 0f;
                            Penis_Skin3.morphValue = 0f;
                        }
                        else
                        {
                            Frsk_Scale_Point.morphValue = Mathf.Max(0f, Frsk_Scale_Point.morphValue - 0.01f);
                            // same end values as the tracking branch above reaches with the target far away: the amount sliders,
                            // not fixed numbers (which ignored a slider that had been turned down)
                            GI_big.morphValue = Mathf.Max(Mathf.Min(GI_big_AmountJson.val, 0f), GI_big.morphValue - 0.01f);
                            GI_small.morphValue = Mathf.Min(Mathf.Max(GI_small_AmountJson.val, 0f), GI_small.morphValue + 0.01f);
                            PBMFS01.morphValue = Mathf.Min(Mathf.Max(PBMFS01_AmountJson.val, 0f), PBMFS01.morphValue + 0.01f);
                            Penis_Skin3.morphValue = Mathf.Max(-0.4f, Penis_Skin3.morphValue - 0.01f);
                            Hoodie_Retracted.morphValue = 0f;
                            Hoodie_Retracted_More.morphValue = 0f;
                        }

                        for (int i = 0; i < _alternateMorphs.Count; i++)
                        {
                            DAZMorph alt = _alternateMorphs[i];
                            if (_alternateMorphNames[i] == _foreskinMorpheChooser.val)
                            {
                                alt.morphValue = Mathf.Min(1f, alt.morphValue + 0.01f);
                            }
                            else
                            {
                                alt.morphValue = 0f;
                            }
                        }
                        _foreSkinTargetEntryOffset = 0f;
                    }
                }
            }
        }
        catch (Exception e)
        {
            SuperController.LogError($"{nameof(PoleInTheHole)}.{nameof(FixedUpdate)}: {e}");
        }
    }
}

} // namespace ToumeiHitsuji end

