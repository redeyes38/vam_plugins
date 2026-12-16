using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using System.Linq;
using System.Globalization;
using System.Text;
using SimpleJSON;
using MVR.FileManagementSecure;

namespace Redeyes
{
public class DiviningLipsAndHands : MVRScript
{
    protected bool isSceneLoaded = false;
    protected string settings_path = "Saves\\PluginData\\redeyes\\divininglipsandhands";
    protected string settings_file = "Saves\\PluginData\\redeyes\\divininglipsandhands\\config.cfg";
    protected JSONStorableBool scene_overrides_session_plugin = new JSONStorableBool("Allow scene plugin copy to override", true);
    protected bool running_plugin = false;

    // ---------------------------------------------------------------------------------------------
    // FINGER BONES
    // Every finger segment of a Person is exposed through "<Left|Right>HandFingerControl" as bend /
    // spread values in degrees, which drive the physics finger joints. (VaM's own thumb twist param
    // does nothing, so the thumb roll is added directly onto the Thumb1 joint, see ApplyThumbRoll.) They only have an
    // effect while the hand's "<Left|Right>HandControl" Finger Control Mode is not "Morphs", so while
    // a hand is engaged its mode is switched to "JSONParams"; the original mode (and the original
    // values) are put back when the hand is disengaged.
    // ---------------------------------------------------------------------------------------------
    protected const int POSE_PENIS = 0;
    protected const int POSE_TIT = 1;
    protected const int POSE_IDLE = 2;
    protected const int POSE_VAG_VERTICAL = 3;     // "Index & Middle" style (also the slot of the one vagina editor)
    protected const int POSE_VAG_HORIZONTAL = 4;   // "Middle & Ring" style
    protected const int POSE_TESTES = 5;           // added last so older saved pose data (5 poses) still loads
    protected const int POSE_COUNT = 6;
    protected const int POSE_PARAMS = 21;   // 4 fingers x (prox, mid, dist bend + spread) + thumb (prox, mid, dist bend, spread, twist)

    protected static readonly string[] PoseNames = new string[] { "Penis Grip", "Nipple Grip", "Idle", "Vagina: Index & Middle", "Vagina: Middle & Ring", "Testes Grip" };
    protected static readonly string[] PoseParamNames = new string[] {
        "Index Prox Bend", "Index Mid Bend", "Index Dist Bend", "Index Spread",
        "Middle Prox Bend", "Middle Mid Bend", "Middle Dist Bend", "Middle Spread",
        "Ring Prox Bend", "Ring Mid Bend", "Ring Dist Bend", "Ring Spread",
        "Pinky Prox Bend", "Pinky Mid Bend", "Pinky Dist Bend", "Pinky Spread",
        "Thumb Prox Bend", "Thumb Mid Bend", "Thumb Dist Bend", "Thumb Spread", "Thumb Twist"
    };
    protected static readonly string[] FingerIds = new string[] { "thumb", "index", "middle", "ring", "pinky" };
    protected static readonly string[] SegmentIds = new string[] { "Proximal", "Middle", "Distal" };

    // Angles in degrees at a pose amount of 1.0 (fully closed). Starting guesses - tune with the sliders in the plugin UI.
    protected static float[][] BuildDefaultPoseData()
    {
        float[][] d = new float[POSE_COUNT][];
        d[POSE_PENIS] = new float[] {
            33.28f, 63.835f, 27.931f, -8.857f,     // index
            51.315f, 49.597f, 39.454f, -10.908f,   // middle
            41.381f, 53.944f, 13.654f, -5.39f,     // ring
            27.689f, 43.352f, 27.664f, -17.334f,   // pinky
            6.198f, 29.167f, 37.854f, -13.105f, -32.594f  // thumb (spread, twist)
        };
        d[POSE_TIT] = new float[] {
            40f, 55f, 35f, 0f,
            45f, 60f, 40f, 0f,
            45f, 60f, 40f, 0f,
            40f, 55f, 35f, 0f,
            25f, 30f, 25f, 15f, 0f
        };
        // resting angles of a still hand (these are what you see at amount 1.0, the idle logic varies them +/-)
        d[POSE_IDLE] = new float[] {
            1.246f, 24f, 16f, -0.383f,
            6.35f, 26f, 16f, 0f,
            4.489f, 26f, 16f, -4.624f,
            -1.237f, 24f, 16.758f, -11.941f,
            35.374f, 22.553f, 3.931f, 17.314f, 0f
        };
        // vagina fingering: starting guesses (index + middle go in, ring + pinky curled out of the way) - tune with Finger Test Hold
        d[POSE_VAG_VERTICAL] = new float[] {
            -0.479f, -1.649f, 22.449f, 9.631f,   // index
            0.178f, 12.041f, 15f, -8.979f,       // middle
            73.583f, 89.16f, 56.714f, -5.394f,   // ring
            63.295f, 68.106f, 61.1f, -13.866f,   // pinky
            80.745f, 86.983f, 68.948f, 15f, -13.099f  // thumb (spread, twist)
        };
        d[POSE_VAG_HORIZONTAL] = new float[] {
            -14.753f, 3.318f, 15f, 10.4f,        // index
            11.168f, 56.719f, 15f, -3.972f,      // middle
            12.151f, 54.41f, 5.83f, -8.473f,     // ring
            -13.65f, -11.942f, 2.766f, 0f,       // pinky
            29.242f, 37.337f, 14.955f, 25.263f, -36.211f  // thumb (spread, twist)
        };
        // testes: starts as a copy of the nipple grip - tune it on the Testes tab
        d[POSE_TESTES] = (float[])d[POSE_TIT].Clone();
        return d;
    }

    protected float[][] _poseData = BuildDefaultPoseData();
    protected JSONStorableString _fingerPoseDataJSON;
    // one editor (sliders + test hold) per pose, indexed by pose
    protected JSONStorableStringChooser[] _testHandChoosers = new JSONStorableStringChooser[POSE_COUNT];
    protected JSONStorableFloat[][] _poseSliders = new JSONStorableFloat[POSE_COUNT][];
    protected JSONStorableFloat[] _testFingerJSONs = new JSONStorableFloat[POSE_COUNT];
    protected JSONStorableFloat[] _testThumbBendJSONs = new JSONStorableFloat[POSE_COUNT];
    protected JSONStorableFloat[] _testThumbInOutJSONs = new JSONStorableFloat[POSE_COUNT];
    protected JSONStorableFloat[] _testThumbTwistJSONs = new JSONStorableFloat[POSE_COUNT];
    protected JSONStorableFloat _fingerCloseSpeedJSON, _idleThumbVariationJSON;
    protected bool _poseUiUpdating = false;
    protected bool _poseDataSelfWrite = false;

    // tabs: Hands / Lips / Debug
    protected const int TAB_HANDS = 0;
    protected const int TAB_LIPS = 1;
    protected const int TAB_TITFUCK = 2;
    protected const int TAB_DEBUG = 3;
    protected const int TAB_COUNT = 4;
    protected static readonly string[] TabNames = new string[] { "Hands", "Lips", "Tit Fuck", "Settings" };
    // sub tabs inside the Hands tab: General (everything not grab specific), Penis Grab, Vagina Fingering, Tit Grab
    protected const int SUB_GENERAL = 0;
    protected const int SUB_PENIS = 1;
    protected const int SUB_VAGINA = 2;
    protected const int SUB_TIT = 3;
    protected const int SUB_TESTES = 4;
    protected const int SUB_COUNT = 5;
    protected static readonly string[] SubNames = new string[] { "General", "Penis", "Vagina", "Tits", "Testes" };
    protected static readonly Color[] TabColors = new Color[] { new Color(0.78f, 0.78f, 0.90f), new Color(0.78f, 0.90f, 0.78f), new Color(0.90f, 0.78f, 0.78f), new Color(0.89f, 0.78f, 0.89f) };
    protected static readonly Color[] SubColors = new Color[] { new Color(0.84f, 0.84f, 0.95f), new Color(0.84f, 0.84f, 0.95f), new Color(0.84f, 0.84f, 0.95f), new Color(0.84f, 0.84f, 0.95f), new Color(0.84f, 0.84f, 0.95f) };
    protected static readonly Color SelectedTabColor = new Color(0.35f, 0.80f, 0.35f);
    protected UIDynamic _subRowLeft, _subRowRight;
    protected UIDynamicButton[] _subButtons = new UIDynamicButton[SUB_COUNT];
    protected Dictionary<Transform, int> _subOf = new Dictionary<Transform, int>();
    protected int _subTaggedLeft = 0, _subTaggedRight = 0, _activeSub = SUB_GENERAL;
    protected bool _uiWasVisible = false;
    protected List<Transform>[] _tabElements = new List<Transform>[] { new List<Transform>(), new List<Transform>(), new List<Transform>(), new List<Transform>() };
    protected UIDynamicButton[] _tabButtons = new UIDynamicButton[TAB_COUNT];
    protected int _uiTaggedLeft = 0, _uiTaggedRight = 0, _activeTab = TAB_HANDS;
    protected JSONStorableString _debugTextJSON;
    protected JSONStorableBool _debugLiveJSON;
    protected JSONStorableBool _showRHandTargetJSON = new JSONStorableBool("Show Right Hand Target", false);
    protected JSONStorableBool _showLHandTargetJSON = new JSONStorableBool("Show Left Hand Target", false);
    protected bool _handPreviewsActive = false;
    protected float _debugNextRefresh = 0f;

    // One hand's finger joints. A class (not part of the PersonInfo struct) so its state survives the struct copies.
    protected class FingerHand
    {
        public bool valid, engaged, targetSet, forceWrite;
        public HandControl control;
        public JSONStorableStringChooser modeParam;
        public JSONStorableBool allowPossessParam;
        public string originalMode = "Morphs";
        // last values handed to this hand, only used by the debug readout
        public string lastTarget = "none";
        public float lastDistance, lastFingerFrac, lastThumbBendFrac, lastThumbInOutFrac, lastThumbOpen;
        public int lastPose = -1;
        // debug markers: where the hand measures from, the chosen target point, and the preview objects showing them
        public bool hasPoints;
        public Vector3 lastHandPoint, lastTargetPoint;
        public string previewType = "";
        public GameObject handPreview, targetPreview;
        public LineRenderer targetLine;
        // index = finger * 3 + segment for bends, finger for spread / twist; finger order: thumb, index, middle, ring, pinky
        public JSONStorableFloat[] bend = new JSONStorableFloat[15];
        public JSONStorableFloat[] spread = new JSONStorableFloat[5];
        public float[] tBend = new float[15], tSpread = new float[5], tTwist = new float[5];   // target
        public float[] cBend = new float[15], cSpread = new float[5], cTwist = new float[5];   // current
        public float[] oBend = new float[15], oSpread = new float[5];   // original values to give back
        public float[] wBend = new float[15], wSpread = new float[5];   // last value written
        // VaM's own thumb twist param does nothing, so the roll is added straight onto the first thumb joint's target rotation
        public ConfigurableJoint thumbJoint;
        public bool isRight;
        public Transform handBone, indexBone, midBone, pinkyBone;   // used to read which way the hand points / faces
        public Quaternion twistBase = Quaternion.identity, twistWritten = Quaternion.identity;
        public bool twistHasWritten;

        public FingerHand(Atom atom, bool right)
        {
            string side = right ? "Right" : "Left";
            control = atom.GetStorableByID(side + "HandControl") as HandControl;
            JSONStorable fingerControl = atom.GetStorableByID(side + "HandFingerControl");
            if (control == null || fingerControl == null) return;
            modeParam = control.GetStringChooserJSONParam("fingerControlMode");
            allowPossessParam = control.GetBoolJSONParam("allowPossessFingerControl");
            if (modeParam == null || allowPossessParam == null) return;
            for (int f = 0; f < 5; f++)
            {
                for (int s = 0; s < 3; s++)
                {
                    bend[f * 3 + s] = fingerControl.GetFloatJSONParam(FingerIds[f] + SegmentIds[s] + "Bend");
                    if (bend[f * 3 + s] == null) return;
                }
                spread[f] = fingerControl.GetFloatJSONParam(FingerIds[f] + "ProximalSpread");
                if (spread[f] == null) return;
            }
            valid = true;
            isRight = right;
            string prefix = right ? "r" : "l";
            foreach (Rigidbody rb in atom.rigidbodies)
            {
                if (rb == null) continue;
                if (rb.name == prefix + "Thumb1") thumbJoint = rb.GetComponent<ConfigurableJoint>();
                else if (rb.name == prefix + "Hand") handBone = rb.transform;
                else if (rb.name == prefix + "Index1") indexBone = rb.transform;
                else if (rb.name == prefix + "Mid1") midBone = rb.transform;
                else if (rb.name == prefix + "Pinky1") pinkyBone = rb.transform;
            }
        }

        // Finger direction and palm normal in world space, from the hand / finger bones. False if a bone is missing.
        public bool GetPalmAxes(out Vector3 fingerDir, out Vector3 palmNormal)
        {
            fingerDir = palmNormal = Vector3.zero;
            if (handBone == null || indexBone == null || midBone == null || pinkyBone == null) return false;
            fingerDir = (midBone.position - handBone.position).normalized;
            // right hand, palm down, fingers forward: pinky is on the +x side and the palm normal is down (= pinky-index x fingers); the left hand mirrors it
            Vector3 across = isRight ? pinkyBone.position - indexBone.position : indexBone.position - pinkyBone.position;
            palmNormal = Vector3.Cross(across, fingerDir).normalized;
            return true;
        }
    }

    protected struct PersonInfo
    {
        public Atom PersonAtom;
        public bool IsFemale;
        public Component atomRHand, atomLHand, atomMouth, atomLThigh, atomRThigh;
        public Vector3 lHandPosOld, rHandPosOld;
        public Component atomRToes, atomLToes;
        public Component testesControl, penisMidControl, penisTipControl;
        public Component rNippleControl, lNippleControl;
        public Component VaginaTrigger;
        public Component ChestTarget;
        public FingerHand fingersR, fingersL;
        public DAZMorph Mouth_Wide_Open, Lips_Close, Lip_Bottom_UP;
        public DAZMorph BJ_DX_Mouth_Open_Shape, BJ_DX_Mouth_Suck_Shape_1, BJ_DX_Mouth_Suck_Shape_2, BJ_DX_Kiss_2;
        public DAZMorph BJ_DX_Mouth_Corner_Depth_L, BJ_DX_Mouth_Corner_Depth_R, BJ_DX_Cheek_Corner_Bulge_L, BJ_DX_Cheek_Corner_Bulge_R;
        public DAZMorph BJ_DX_Mouth_Corner_Height_L, BJ_DX_Mouth_Corner_Height_R, BJ_DX_Cheek_Corner_Width_L, BJ_DX_Cheek_Corner_Width_R;
        public DAZMorph Tongue_In_Out, Tongue_Side_Side, Tongue_Bend, Tongue_Narrow_Wide, Tongue_Thickness;
        public DAZMorph TJ15, TJ334;
        public float fingers_idle_left_lerpValue, fingers_left_timer, fingers_idle_left_speed, fingers_idle_right_lerpValue, fingers_right_timer, fingers_idle_right_speed;
    }


    protected List<PersonInfo> ListOfPersonAtoms = new List<PersonInfo>();

    protected Component potentialRHandTarget, potentialRHandTIPTarget;
    protected Component potentialLHandTarget, potentialLHandTIPTarget;
    protected Component potentialMouthTarget, potentialChestTarget;
    protected float potentialRHandTargetDistance, potentialABSRHandTargetDistance;
    protected float potentialLHandTargetDistance, potentialABSLHandTargetDistance;
    protected float potentialMouthTargetDistance;
    protected float potentialChestTargetDistance;

    protected bool targetWithinDistance;

    protected string MouthTargetType="penis";
    protected string rHandTargetType="penis";
    protected string lHandTargetType="penis";
    protected Vector3 rHandTargetPoint, lHandTargetPoint;   // world position of the chosen hand target (for the debug markers)
    protected string ChestTargetType="penis";

    protected float _tmpPotentialDistance, _tmpPotentialDistance2, _tmpPotentialDistance3;



    protected float mouth_amount, tongue_amount;

    protected float tmp_object_offset;
    protected float move_speed_right;
    protected float move_speed_left;
    protected Vector3 GetOffsetValue = new Vector3(0f, 0f, 0f);

    protected JSONStorableBool _handGraspEnabledJSON = new JSONStorableBool("Hand Grasp & Finger", true);
    protected JSONStorableBool _handIdleEnabledJSON = new JSONStorableBool("Idle Hands", true);
    protected JSONStorableBool _disableFingerControlPossessJSON = new JSONStorableBool("Disable finger control on possess", true);
    protected JSONStorableBool _enablePossessTitGrabJSON = new JSONStorableBool("Allow Possess Tit Grab", true);
    protected JSONStorableBool _lipsSuckEnabledJSON = new JSONStorableBool("Lips suck", true);
    protected JSONStorableBool _lips2ndAnimationEnabledJSON = new JSONStorableBool("Lips 2nd animation", true);
    protected JSONStorableBool _ExtraBJCornerMorphEnabledJSON = new JSONStorableBool("Extra BJ corner morph", true);
    protected JSONStorableBool _ExtraBJBulgeMorphEnabledJSON = new JSONStorableBool("Extra BJ Cheek Bulge morph", true);
    protected JSONStorableBool _TonguePlayEnabledJSON = new JSONStorableBool("Tongue Play", true);
    protected JSONStorableBool _TongueLickRangePointEnabledJSON = new JSONStorableBool("Tongue Lick at Range Point", true);
    protected JSONStorableBool _PenisGraspAnyGenderEnabledJSON = new JSONStorableBool("Penis Grasp Any Gender", false);
    protected JSONStorableBool _titFuckEnabledJSON = new JSONStorableBool("Tit Fuck Morph", true);

    protected JSONStorableStringChooser _vagFingeringChooser;
    protected JSONStorableBool _vagSwapPosesJSON = new JSONStorableBool("Swap Vagina Poses", true);
    protected JSONStorableFloat _vagPalmDownToleranceJSON;
    protected JSONStorableStringChooser _vagDirChooser;
    protected JSONStorableString _vagDirInfoJSON;
    protected static readonly List<string> VagDirChoices = new List<string> { "Off (rotation check)", "+X", "-X", "+Y", "-Y", "+Z", "-Z" };
    protected List<string> _vagFingeringChoices = new List<string>();

    protected JSONStorableFloat _morpheChangeRangeJSON, _morpheNippleChangeRangeJSON;

    protected JSONStorableFloat _handGraspRangeJSON, _vagHandRangeJSON, _vagFingeringRangeJSON, _thumbGraspRangeJSON, _thumbBendRangeJSON, _ChestTFRangeJSON;

    protected JSONStorableFloat DildoOffsetJSON;

    protected JSONStorableFloat _hand_grasp_amountJSON, _hand_tit_grasp_amountJSON, _vag_fingers_amountJSON, _thumb_Bend_amountJSON, _ChestTFAmountJSON, _thumbOpenBendJSON, _thumbOpenSpreadJSON;

    protected JSONStorableFloat _cylinderRadiusAmountJSON, _cylinderHeightAmountJSON;

    protected JSONStorableFloat _return_to_zero_speedJSON;

    protected JSONStorableFloat _vag_fingers_speedJSON, Fingering_minmaxJSON, _idle_fingers_speedJSON, _idle_fingers_bend_amountJSON, _idle_fingers_move_amountJSON;
    protected JSONStorableFloat _BJ_DX_Mouth_Suck_Shape_2_speedJSON, _BJ_tongue_in_out_speedJSON, _cock_lick_speedJSON;
    protected JSONStorableFloat _vagina_lick_speedJSON, _vagina_tongue_in_out_speedJSON;
    protected JSONStorableFloat _kiss_tongue_in_out_speedJSON, _kiss_tongue_bend_speedJSON;

    protected JSONStorableFloat _mouthOpenRangeJSON, _suckRangeJSON, _tonguePenisLickRangeJSON;

    protected JSONStorableFloat _tongueNippleLickRangeJSON, _tongueMouthKissRangeJSON;

    protected JSONStorableFloat Mouth_Open_Wide_Amount_JSON, BJ_DX_Mouth_Suck_Shape_1_AMOUNT_JSON, lips_close_amountJSON, BJ_DX_Mouth_Suck_Shape_2_minmaxJSON;

    protected JSONStorableFloat Tongue_in_out_minmaxJSON, Tongue_side_minmaxJSON;

    protected JSONStorableFloat _minTargetDistanceJSON;

    protected JSONStorableFloat _mouthOffsetXJSON, _mouthOffsetYJSON, _mouthOffsetZJSON;

    protected JSONStorableFloat _handOffsetXJSON, _handOffsetYJSON, _handOffsetZJSON;
    
    protected JSONStorableFloat _chestOffsetXJSON, _chestOffsetYJSON, _chestOffsetZJSON;

    protected JSONStorableFloat _VaginaOffsetXJSON, _VaginaOffsetYJSON, _VaginaOffsetZJSON;

    protected JSONStorableFloat _toeOffsetXJSON, _toeOffsetYJSON, _toeOffsetZJSON;

    protected JSONStorableFloat _testesGraspRangeJSON, _testesGraspAmountJSON, _testesThumbGraspRangeJSON;
    protected JSONStorableFloat _testesOffsetXJSON, _testesOffsetYJSON, _testesOffsetZJSON;


    protected Vector3 yzDirection;
    protected Vector3 xToY;
    protected Vector3 projection;

    protected float BJ_DX_Mouth_Suck_Shape_2_speed = 2.0f;
    protected float BJ_lerpValue;
    protected float BJ_timer;

    protected float fingers_speed = 2.0f;
    protected float fingers_lerpValue;
    protected float fingers_timer;

    protected float fingers_idle_speed = 2.0f;

    protected float Tongue_inout_speed = 2.0f;
    protected float Tongue_inout_lerpValue;
    protected float Tongue_inout_timer;

    protected float Tongue_speed = 2.0f;
    protected float Tongue_speed2 = 2.0f;
    protected float Tongue_lerpValue, Tongue_lerpValue2;
    protected float Kissing_lerpValue, Kissing_lerpValue2;
    protected float Kissing_speed = 2.0f;
    protected float Tongue_timer, Tongue_timer2;
    protected float Kissing_timer;
    protected float forwardBackwardRatio = 0.5f;
    protected bool isMovingForward = true;
    protected float proportion;

    protected float nipple_mouth_offset = 0.12f;
    protected float nipple_suck_offset = 0.10f;
    protected float nipple_suck_animation_offset;

    protected float mouth_mouth_offset = 0.12f;
    protected float mouth_suck_offset = 0.08f;

    protected float vag_mouth_offset = 0.015f;
    protected float vag_suck_offset = 0.015f;

    protected float alignmentThreshold = 45f; 
    protected float angleDifference;

    protected string alignment;

    protected Quaternion rotationDifference;
    protected Vector3 eulerDifference;

    protected Vector3 offset, axis;
    protected float cylinderProjection, lateralDistance;

    private void SaveSettingFile(JSONStorableBool value)
    {
        if(isSceneLoaded)
        {
            if ( containingAtom.type == "SessionPluginManager")
            {
                SuperController.LogMessage("Saving settings");
                if (!FileManagerSecure.DirectoryExists(settings_path)) {
                    FileManagerSecure.CreateDirectory(settings_path);
                }

                var newData = new JSONClass {
                    { "scene_overrides_session_plugin", scene_overrides_session_plugin.val.ToString() },
                };

                FileManagerSecure.WriteAllText(settings_file, newData.ToString(""));
            }
        }
    }

    private bool LoadSettingFile()
    {
        if (FileManagerSecure.FileExists(settings_file))
        {
            var raw = FileManagerSecure.ReadAllText(settings_file);
            JSONNode parsed = JSON.Parse(raw);
            JSONClass data = parsed == null ? null : parsed.AsObject;
            // corrupt or empty config file: fall back to the current value instead of throwing
            if (data == null || data["scene_overrides_session_plugin"] == null) return scene_overrides_session_plugin.val;
            return data["scene_overrides_session_plugin"].AsBool;
        }
        else
        {
            SaveSettingFile(scene_overrides_session_plugin);
            return scene_overrides_session_plugin.val;
        }
    }

    ///////////////////////
    // PRESETS
    ///////////////////////

    // The hand morphs older versions (v43 and earlier) drove before the finger bones took over. A scene saved with one of
    // them still set would keep that hand shape on top of the finger bones, so they are put back to zero when a person is picked up.
    protected static readonly string[] RetiredHandMorphs = new string[] {
        "Penis_Grip_R", "Penis Grip L", "Penis Grip Rm", "Penis Grip Lm", "Penis_Grip_RmC", "Penis_Grip_LmC",   // the package also holds the helper morphs the two controls drive
        "Right Thumb Bend", "Right Thumb Grasp", "Right Thumb In-Out", "Right Hand Straighten", "Right Fingers Grasp", "Right Pinky Finger Bend", "Right Ring Finger Bend",
        "Left Thumb Bend", "Left Thumb Grasp", "Left Thumb In-Out", "Left Hand Straighten", "Left Fingers Grasp", "Left Pinky Finger Bend", "Left Ring Finger Bend",
        "Pussy Finger.R", "Pussy Finger.L", "Pussy Finger Bend.R", "Pussy Finger Bend.L",
        "Pussy-Finger2.R", "Pussy-Finger2.L", "Pussy-Finger2_Bend.R", "Pussy-Finger2_Bend.L"
    };

    protected void ResetRetiredHandMorphs(GenerateDAZMorphsControlUI morphUI, Atom personAtom)
    {
        int reset = 0;
        foreach (string morphName in RetiredHandMorphs)
        {
            try
            {
                DAZMorph morph = morphUI.GetMorphByDisplayName(morphName);   // null when that morph pack is not installed
                if (morph != null && Mathf.Abs(morph.morphValue) > 0.0001f)
                {
                    morph.morphValue = 0f;
                    reset++;
                }
            }
            catch (Exception) { }
        }
        if (reset > 0) SuperController.LogMessage("DiviningLipsAndHands: reset " + reset + " old hand morphs to 0 on " + personAtom.uid);
    }

    protected string PresetFolder { get { return settings_path + "\\presets"; } }

    // Every storable the plugin registers goes into the preset except what config.cfg already holds
    protected void StripConfigValues(JSONClass json)
    {
        json.Remove("id");
        json.Remove(scene_overrides_session_plugin.name);
    }

    protected void SavePresetDialog()
    {
        try
        {
            if (!FileManagerSecure.DirectoryExists(PresetFolder)) FileManagerSecure.CreateDirectory(PresetFolder);
            var browser = SuperController.singleton.fileBrowserUI;
            browser.SetTitle("Save DiviningLipsAndHands preset");
            browser.fileRemovePrefix = null;
            browser.hideExtension = false;
            browser.keepOpen = false;
            browser.fileFormat = "json";
            browser.defaultPath = PresetFolder;
            browser.showDirs = true;
            browser.shortCuts = null;
            browser.browseVarFilesAsDirectories = false;
            browser.SetTextEntry(true);
            browser.Show(SavePresetToFile);
            browser.ActivateFileNameField();
        }
        catch (Exception e)
        {
            SuperController.LogError("DiviningLipsAndHands: save preset dialog failed: " + e);
        }
    }

    protected void SavePresetToFile(string path)
    {
        if (string.IsNullOrEmpty(path)) return;   // cancelled
        try
        {
            if (!path.ToLower().EndsWith(".json")) path += ".json";
            JSONClass json = GetJSON(true, true, true);
            StripConfigValues(json);
            FileManagerSecure.WriteAllText(path, json.ToString(""));
            SuperController.LogMessage("DiviningLipsAndHands: preset saved to " + path);
        }
        catch (Exception e)
        {
            SuperController.LogError("DiviningLipsAndHands: save preset failed: " + e);
        }
    }

    // Restoring an empty preset with "set missing to default" puts every registered property back to its default.
    // The config.cfg value is kept as it was.
    protected void ResetToDefaults()
    {
        try
        {
            bool keepOverride = scene_overrides_session_plugin.val;
            RestoreFromJSON(new JSONClass(), true, true, null, true);
            if (scene_overrides_session_plugin.val != keepOverride) scene_overrides_session_plugin.val = keepOverride;
            LoadPoseIntoSliders();
            SuperController.LogMessage("DiviningLipsAndHands: reset to defaults");
        }
        catch (Exception e)
        {
            SuperController.LogError("DiviningLipsAndHands: reset to defaults failed: " + e);
        }
    }

    protected void LoadPresetDialog()
    {
        try
        {
            if (!FileManagerSecure.DirectoryExists(PresetFolder)) FileManagerSecure.CreateDirectory(PresetFolder);
            SuperController.singleton.GetMediaPathDialog(LoadPresetFromFile, "json", PresetFolder);
        }
        catch (Exception e)
        {
            SuperController.LogError("DiviningLipsAndHands: load preset dialog failed: " + e);
        }
    }

    protected void LoadPresetFromFile(string path)
    {
        if (string.IsNullOrEmpty(path)) return;   // cancelled
        try
        {
            JSONNode parsed = JSON.Parse(FileManagerSecure.ReadAllText(path));
            JSONClass json = parsed == null ? null : parsed.AsObject;
            if (json == null) { SuperController.LogError("DiviningLipsAndHands: " + path + " is not a valid preset"); return; }
            StripConfigValues(json);
            // properties missing from the file keep their current value
            RestoreFromJSON(json, true, true, null, false);
            LoadPoseIntoSliders();
            SuperController.LogMessage("DiviningLipsAndHands: preset loaded from " + path);
        }
        catch (Exception e)
        {
            SuperController.LogError("DiviningLipsAndHands: load preset failed: " + e);
        }
    }

    public bool IsTargetInCylinder(Transform testTarget, Vector3 testTargetVector3, Transform BaseTarget, Vector3 BaseTargetVector3)
    {
        // Calculate offset from cylinder bottom to vertex
        offset = testTarget.transform.TransformPoint(testTargetVector3) - BaseTarget.transform.TransformPoint(BaseTargetVector3);
        //axis = (BaseTarget.rotation * Quaternion.Euler(90, 180, 0)).eulerAngles;
        axis = BaseTarget.up;

        // Project offset onto cylinder axis
        cylinderProjection = Vector3.Dot(offset, axis);

        // Check if vertex is vertically within the cylinder's bounds
        // Calculate distance from the projected point on axis to cylinder's axis
        lateralDistance = Vector2.Distance(new Vector2(offset.x, offset.z), new Vector2(axis.x, axis.z) * cylinderProjection);
        if (cylinderProjection >= -(_cylinderHeightAmountJSON.val) && cylinderProjection <= (_cylinderHeightAmountJSON.val) && lateralDistance <= _cylinderRadiusAmountJSON.val)
        {
                //SuperController.LogMessage(testTarget.position + " " + BaseTarget.position + " v " + cylinderProjection + " radius " + lateralDistance + " inside cylinder");
                return true;
        }
        else
        {
            //SuperController.LogMessage(testTarget.position + " " + BaseTarget.position + " v " + cylinderProjection + " radius " + lateralDistance + " Vertex is outside bounds");
            return false;
        }
    }

    /*public static bool IsFemale(Atom person)
    {
        bool retVal = true;
        DAZCharacter character = person.GetComponentInChildren<DAZCharacter>();
        if (character != null)
        {
            retVal = !character.isMale;
        }
        return retVal;
    }*/

    protected void syncPersonAtoms()
    {
        if(isSceneLoaded)
        {
            //SuperController.LogMessage("syncPersonAtoms");

            List<Atom> tmp_ListOfPersonAtoms;
            tmp_ListOfPersonAtoms = SuperController.singleton.GetAtoms().Where(atom => atom.type == "Person" || atom.type == "Dildo").ToList();
            // hand the old finger objects back to VaM before they are dropped, otherwise a hand could stay in JSONParams mode
            ReleaseAllFingerBones();
            ListOfPersonAtoms.Clear();
            foreach (Atom personAtom in tmp_ListOfPersonAtoms)
            {
                PersonInfo personInfo;
                personInfo.PersonAtom = personAtom;
                personInfo.fingers_idle_left_lerpValue = 0f;
                personInfo.fingers_left_timer = 0f;
                personInfo.fingers_idle_left_speed = 1f;
                personInfo.fingers_idle_right_lerpValue = 0f;
                personInfo.fingers_right_timer = 0f;
                personInfo.fingers_idle_right_speed = 1f;
                personInfo.fingersR = null;
                personInfo.fingersL = null;

                if (personAtom.type == "Person")
                {
                    //personInfo.IsFemale = IsFemale(personAtom);
                    personInfo.atomRHand = personAtom.rigidbodies.First(rb => rb.name == "rHand");
                    personInfo.atomLHand = personAtom.rigidbodies.First(rb => rb.name == "lHand");
                    personInfo.lHandPosOld = personInfo.atomLHand.transform.TransformPoint(GetOffset("lHand"));
                    personInfo.rHandPosOld = personInfo.atomRHand.transform.TransformPoint(GetOffset("rHand"));
                    personInfo.atomMouth = personAtom.rigidbodies.First(rb => rb.name == "LipTrigger");
                    personInfo.atomLThigh = personAtom.freeControllers.First(fc => fc.name == "lThighControl");
                    personInfo.atomRThigh = personAtom.freeControllers.First(fc => fc.name == "rThighControl");
                    personInfo.atomRToes = personAtom.rigidbodies.First(rb => rb.name == "rToe");
                    personInfo.atomLToes = personAtom.rigidbodies.First(rb => rb.name == "lToe");
                    personInfo.testesControl = personAtom.freeControllers.First(fc => fc.name == "testesControl");
                    personInfo.penisMidControl = personAtom.freeControllers.First(fc => fc.name == "penisMidControl");
                    personInfo.ChestTarget = personAtom.rigidbodies.First(rb => rb.name == "chest");
                    personInfo.fingersR = new FingerHand(personAtom, true);
                    personInfo.fingersL = new FingerHand(personAtom, false);

                    DAZCharacterSelector dcs = personAtom.GetStorableByID("geometry") as DAZCharacterSelector;
                    if (dcs == null || dcs.morphsControlUI == null) continue;
                    GenerateDAZMorphsControlUI morphUI = dcs.morphsControlUI;



                    ResetRetiredHandMorphs(morphUI, personAtom);

                    personInfo.Mouth_Wide_Open  = morphUI.GetMorphByDisplayName("Mouth Open Wide");
                    personInfo.BJ_DX_Mouth_Open_Shape  = morphUI.GetMorphByDisplayName("[BJ DX] Mouth Open Shape");
                    personInfo.BJ_DX_Mouth_Suck_Shape_1  = morphUI.GetMorphByDisplayName("[BJ DX] Mouth Suck Shape 1");
                    personInfo.BJ_DX_Mouth_Suck_Shape_2  = morphUI.GetMorphByDisplayName("[BJ DX] Mouth Suck Shape 2");
                    personInfo.BJ_DX_Kiss_2  = morphUI.GetMorphByDisplayName("BJ DX Kiss 2");

                    personInfo.BJ_DX_Mouth_Corner_Depth_L = morphUI.GetMorphByDisplayName("[BJ DX] Mouth Corner Depth L");
                    personInfo.BJ_DX_Mouth_Corner_Depth_R = morphUI.GetMorphByDisplayName("[BJ DX] Mouth Corner Depth R");
                    personInfo.BJ_DX_Cheek_Corner_Bulge_L = morphUI.GetMorphByDisplayName("[BJ DX] Cheek Corner Bulge L");
                    personInfo.BJ_DX_Cheek_Corner_Bulge_R = morphUI.GetMorphByDisplayName("[BJ DX] Cheek Corner Bulge R");

                    personInfo.BJ_DX_Mouth_Corner_Height_L = morphUI.GetMorphByDisplayName("[BJ DX] Mouth Corner Height L");
                    personInfo.BJ_DX_Mouth_Corner_Height_R = morphUI.GetMorphByDisplayName("[BJ DX] Mouth Corner Height R");
                    personInfo.BJ_DX_Cheek_Corner_Width_L = morphUI.GetMorphByDisplayName("[BJ DX] Mouth Corner Width L");
                    personInfo.BJ_DX_Cheek_Corner_Width_R = morphUI.GetMorphByDisplayName("[BJ DX] Mouth Corner Width R");

                    personInfo.Tongue_In_Out  = morphUI.GetMorphByDisplayName("Tongue In-Out");
                    personInfo.Tongue_Side_Side  = morphUI.GetMorphByDisplayName("Tongue Side-Side");
                    personInfo.Tongue_Bend  = morphUI.GetMorphByDisplayName("Tongue Bend Tip");
                    personInfo.Tongue_Narrow_Wide  = morphUI.GetMorphByDisplayName("Tongue Narrow-Wide");
                    personInfo.Tongue_Thickness  = morphUI.GetMorphByDisplayName("Tongue Thickness");
                    
                    personInfo.TJ15  = morphUI.GetMorphByDisplayName("tj15");
                    personInfo.TJ334  = morphUI.GetMorphByDisplayName("tj334");

                    if (morphUI.GetMorphByDisplayName("Lips Close") == null || morphUI.GetMorphByDisplayName("Lip Bottom Up") == null)
                    {
                        personInfo.IsFemale=false;
                        personInfo.Lips_Close  = null;
                        personInfo.Lip_Bottom_UP  = null;
                    }
                    else
                    {
                        personInfo.IsFemale=true;
                        personInfo.Lips_Close  = morphUI.GetMorphByDisplayName("Lips Close");
                        personInfo.Lip_Bottom_UP  = morphUI.GetMorphByDisplayName("Lip Bottom Up");
                        if (personInfo.TJ15 == null || personInfo.TJ334 == null)
                        {
                            SuperController.LogError("Missing 1 or more of the following morphes -> \nhttps://hub.virtamate.com/resources/bj-deluxe.23492/ -> AnalogueBob.BJ_Deluxe.2.var \nhttps://hub.virtamate.com/resources/tits-job-support-morph.41935/ -> ggGG.titsjob_morphpack4.1.var\nPLEASE DOWNLOAD ALL DEPENDENCIES");
                            DestroyImmediate(this);
                            return;
                        }
                    }

                    if (personInfo.Mouth_Wide_Open == null || 
                    personInfo.BJ_DX_Mouth_Open_Shape == null || 
                    personInfo.BJ_DX_Mouth_Suck_Shape_1 == null || 
                    personInfo.BJ_DX_Mouth_Suck_Shape_2 == null || 
                    personInfo.BJ_DX_Kiss_2 == null || 
                    personInfo.BJ_DX_Mouth_Corner_Depth_L  ==null || 
                    personInfo.BJ_DX_Mouth_Corner_Depth_R == null || 
                    personInfo.BJ_DX_Cheek_Corner_Bulge_L  ==null || 
                    personInfo.BJ_DX_Cheek_Corner_Bulge_R == null || 
                    personInfo.BJ_DX_Mouth_Corner_Height_L == null || 
                    personInfo.BJ_DX_Mouth_Corner_Height_R == null || 
                    personInfo.BJ_DX_Cheek_Corner_Width_L == null || 
                    personInfo.BJ_DX_Cheek_Corner_Width_R == null)
                    {
                        SuperController.LogError("Missing 1 or more of the following morphes -> \nhttps://hub.virtamate.com/resources/bj-deluxe.23492/ -> AnalogueBob.BJ_Deluxe.2.var \nhttps://hub.virtamate.com/resources/tits-job-support-morph.41935/ -> ggGG.titsjob_morphpack4.1.var\nPLEASE DOWNLOAD ALL DEPENDENCIES");
                        DestroyImmediate(this);
                        return;
                    }

                    if (_PenisGraspAnyGenderEnabledJSON.val || !personInfo.IsFemale)
                    {
                        personInfo.testesControl = personInfo.PersonAtom.freeControllers.First(fc => fc.name == "testesControl");
                        personInfo.penisMidControl = personInfo.PersonAtom.freeControllers.First(fc => fc.name == "penisMidControl");
                        personInfo.penisTipControl = personInfo.PersonAtom.freeControllers.First(fc => fc.name == "penisTipControl");
                        personInfo.VaginaTrigger = null;
                    }
                    else
                    {
                        personInfo.testesControl = null;
                        personInfo.penisMidControl = null;
                        personInfo.penisTipControl = null;
                        personInfo.VaginaTrigger = personInfo.PersonAtom.rigidbodies.First(rb => rb.name == "VaginaTrigger");
                    }

                    if ( personInfo.IsFemale)
                    {
                        personInfo.rNippleControl = personInfo.PersonAtom.freeControllers.First(fc => fc.name == "rNippleControl");
                        personInfo.lNippleControl = personInfo.PersonAtom.freeControllers.First(fc => fc.name == "lNippleControl");
                    }
                    else
                    {
                        personInfo.rNippleControl = null;
                        personInfo.lNippleControl = null;
                    }
                }
                else
                {
                    if(personInfo.PersonAtom.type == "Dildo")
                    {
                        personInfo.testesControl = personInfo.PersonAtom.freeControllers.First(fc => fc.name == "control");
                        personInfo.penisMidControl = personInfo.PersonAtom.freeControllers.First(fc => fc.name == "control");
                        personInfo.penisTipControl = personInfo.PersonAtom.freeControllers.First(fc => fc.name == "control");
                    }
                    else
                    {
                        personInfo.testesControl = null;
                        personInfo.penisMidControl = null;
                        personInfo.penisTipControl = null;
                    }
                    personInfo.IsFemale = false;
                    personInfo.atomRHand = null;
                    personInfo.atomLHand = null;
                    personInfo.lHandPosOld = Vector3.zero;
                    personInfo.rHandPosOld = Vector3.zero;
                    personInfo.atomMouth = null;
                    personInfo.atomLThigh = null;
                    personInfo.atomRThigh = null;
                    personInfo.atomRToes = null;
                    personInfo.atomLToes = null;
                    personInfo.rNippleControl = null;
                    personInfo.lNippleControl = null;
                    personInfo.VaginaTrigger = null;
                    personInfo.ChestTarget = null;



                    personInfo.Mouth_Wide_Open  = null;
                    personInfo.BJ_DX_Mouth_Open_Shape  = null;
                    personInfo.BJ_DX_Mouth_Suck_Shape_1  = null;
                    personInfo.BJ_DX_Mouth_Suck_Shape_2  = null;
                    personInfo.BJ_DX_Kiss_2 = null;
                    personInfo.BJ_DX_Mouth_Corner_Depth_L = null;
                    personInfo.BJ_DX_Mouth_Corner_Depth_R = null;
                    personInfo.BJ_DX_Cheek_Corner_Bulge_L = null;
                    personInfo.BJ_DX_Cheek_Corner_Bulge_R = null;
                    personInfo.BJ_DX_Mouth_Corner_Height_L = null;
                    personInfo.BJ_DX_Mouth_Corner_Height_R = null;
                    personInfo.BJ_DX_Cheek_Corner_Width_L = null;
                    personInfo.BJ_DX_Cheek_Corner_Width_R = null;
                    personInfo.Tongue_In_Out  = null;
                    personInfo.Tongue_Side_Side  = null;
                    personInfo.Tongue_Bend  = null;
                    personInfo.Lips_Close  = null;
                    personInfo.Lip_Bottom_UP = null;
                    personInfo.Tongue_Narrow_Wide  = null;
                    personInfo.Tongue_Thickness  = null;
                    personInfo.TJ15 = null;
                    personInfo.TJ334 = null;
                }
                ListOfPersonAtoms.Add(personInfo);
            }
            // a scene load restores the morph values of the persons after this runs, so go over the old hand morphs again a bit later
            CancelInvoke("ResetRetiredHandMorphsLater");
            Invoke("ResetRetiredHandMorphsLater", 2f);
            Invoke("ResetRetiredHandMorphsLater", 6f);
        }
    }

    protected void ResetRetiredHandMorphsLater()
    {
        try
        {
            foreach (PersonInfo p in ListOfPersonAtoms)
            {
                if (p.PersonAtom == null || p.PersonAtom.type != "Person") continue;
                DAZCharacterSelector dcs = p.PersonAtom.GetStorableByID("geometry") as DAZCharacterSelector;
                if (dcs == null || dcs.morphsControlUI == null) continue;
                ResetRetiredHandMorphs(dcs.morphsControlUI, p.PersonAtom);
            }
        }
        catch (Exception e)
        {
            SuperController.LogError("DiviningLipsAndHands: resetting old hand morphs failed: " + e);
        }
    }

    // Create VaM-UI Float slider
    public static JSONStorableFloat SetupSlider(MVRScript script, string format, string label, float defaultValue, float minValue, float maxValue, bool rightSide)
    {
        JSONStorableFloat storable = new JSONStorableFloat(label, defaultValue, minValue, maxValue, true, true);
        storable.storeType = JSONStorableParam.StoreType.Full;
        UIDynamicSlider slidertmp = script.CreateSlider(storable, rightSide);
        slidertmp.valueFormat = format;
        script.RegisterFloat(storable);
        return storable;
    }
    
    public void check_if_to_run()
    {
        if(isSceneLoaded && containingAtom != null)
        {
            bool wasRunning = running_plugin;
            running_plugin=true;
            scene_overrides_session_plugin.val = LoadSettingFile();

            //SuperController.LogMessage("containingAtom.type " + containingAtom.type + " scene_overrides_session_plugin.val " + scene_overrides_session_plugin.val);
            if ( containingAtom.type == "SessionPluginManager" && scene_overrides_session_plugin.val == true)
            {
                //SuperController.LogMessage($"I'm a session plugin");
                List<MVRScript> pluginList = new List<MVRScript>();
                foreach (Atom atom in SuperController.singleton.GetAtoms())
                {
                    MVRPluginManager manager = atom.GetStorableByID("PluginManager") as MVRPluginManager;
                    if (manager != null)
                    {
                        Transform pluginsRoot = manager.gameObject.transform.Find("Plugins");
                        if (pluginsRoot == null) continue;
                        foreach (Transform transform in pluginsRoot)
                        {
                            MVRScript pluginStorable = transform.gameObject.GetComponent<MVRScript>();
                            if (pluginStorable != null && pluginStorable.name.Contains("Redeyes.DiviningLipsAndHands"))
                            {
                                //SuperController.LogMessage("DiviningLipsandHands running as a scene plugin - disabled as session");
                                running_plugin=false;
                            }
                        }
                    }
                }
            }

            if (containingAtom.type == "CoreControl" && scene_overrides_session_plugin.val == false)
            {
                //SuperController.LogMessage($"I'm a scene plugin");
                MVRPluginManager sessionManager = SuperController.singleton.GetComponentInChildren<MVRPluginManager>();
                foreach (var storable in (sessionManager == null ? new MVRScript[0] : sessionManager.GetComponentsInChildren<MVRScript>())
                    .Where(s => s.name.Contains("Redeyes.DiviningLipsAndHands")))
                {
                    if(containingAtom.type == "CoreControl")
                    {
                        //SuperController.LogMessage("DiviningLipsandHands running as a session plugin - disabled as scene");
                        running_plugin=false;
                    }
                }
            }
            if(running_plugin && containingAtom.type == "CoreControl")
            {
                SuperController.LogMessage("DiviningLipsandHands running as a scene plugin");
            }
            if(running_plugin && containingAtom.type == "SessionPluginManager")
            {
                SuperController.LogMessage("DiviningLipsandHands running as a session plugin");
            }
            // this copy was just switched off (the other plugin copy takes over): give the fingers and morphs back
            if (wasRunning && !running_plugin) cleanup(true);
            //SuperController.LogMessage("running_plugin status " + running_plugin + " type " + containingAtom.type);
        }
    }

    public override void Init()
    {
        UIDynamicTextField text = null;
        try
        {

            if (containingAtom.type != "CoreControl" && containingAtom.type != "SessionPluginManager")
            {
                SuperController.LogError($"Please load DiviningLipsAndHands as a Session or Scene Plugin, not with a '{containingAtom.type}' atom.");
                DestroyImmediate(this);
                return;
            }
            
            check_if_to_run();

            SuperController.singleton.onSceneLoadedHandlers += OnSceneLoaded;
            SuperController.singleton.onAtomUIDsChangedHandlers += OnAtomUIDsChanged;
            SuperController.LogMessage("Starting DiviningLipsAndHands");

// TAB BUTTONS (these, and the session plugin toggle below, stay visible on every tab)
            // Same idea as VamTimeline's ScreenTabs: one horizontal row of buttons, the selected one is not interactable.
            // Top level row, always visible
            // (each row is split over the left and right column so together they span the whole width)
            CreateButtonRow(false, 48f, TabNames, TabColors, 26, _tabButtons, 0, 2, SetTab);
            CreateButtonRow(true, 48f, TabNames, TabColors, 26, _tabButtons, 2, TAB_COUNT - 2, SetTab);
            // Sub row, one level down, only visible while the Hands tab is open
            _subRowLeft = CreateButtonRow(false, 44f, SubNames, SubColors, 24, _subButtons, 0, 3, SetSub);
            _subRowRight = CreateButtonRow(true, 44f, SubNames, SubColors, 24, _subButtons, 3, SUB_COUNT - 3, SetSub);

// LEFT SIDE
            SkipTaggedUI();   // the tab rows above stay visible on every tab
            SkipSub();
            if ( containingAtom.type == "SessionPluginManager")
            {
                scene_overrides_session_plugin.storeType = JSONStorableParam.StoreType.Full;
                scene_overrides_session_plugin.setCallbackFunction += (bool isChecked) => {
                    SaveSettingFile(scene_overrides_session_plugin);
                    check_if_to_run();
                };
                RegisterBool(scene_overrides_session_plugin);
                CreateToggle(scene_overrides_session_plugin, true);   // right column, Settings tab only
            }
            TagNewUI(TAB_DEBUG);

            // everything created from here on is assigned to a tab with TagNewUI
            SkipSub();

            _handGraspEnabledJSON.storeType = JSONStorableParam.StoreType.Full;
            _handGraspEnabledJSON.setCallbackFunction += (bool isChecked) => {
                cleanup();
            };
            RegisterBool(_handGraspEnabledJSON);
            CreateToggle(_handGraspEnabledJSON, true);

            _handIdleEnabledJSON.storeType = JSONStorableParam.StoreType.Full;
            _handIdleEnabledJSON.setCallbackFunction += (bool isChecked) => {
                cleanup();
            };
            RegisterBool(_handIdleEnabledJSON);
            CreateToggle(_handIdleEnabledJSON, true);
            MarkSub(SUB_GENERAL);



            _vagFingeringChoices.Add("Index & Middle");
            _vagFingeringChoices.Add("Middle & Ring");
            _vagFingeringChooser = new JSONStorableStringChooser("Vagina Fingering", _vagFingeringChoices, "Index & Middle", "Vagina Pose To Edit",(string name) => {
                    LoadPoseIntoSliders();   // the vagina sliders / test hold show the pose that was picked
                });
            RegisterStringChooser(_vagFingeringChooser);
            CreatePopup(_vagFingeringChooser, true);
            MarkSub(SUB_VAGINA);

            // which of the two poses the hand's rotation to the vagina picks: tick to swap them
            _vagSwapPosesJSON.storeType = JSONStorableParam.StoreType.Full;
            _vagSwapPosesJSON.setCallbackFunction += (bool isChecked) => {
                cleanup();
            };
            RegisterBool(_vagSwapPosesJSON);
            CreateToggle(_vagSwapPosesJSON, true);
            // Middle & Ring is used while the fingers point along this axis of the vagina trigger (within the tolerance); cycle through to find the right one
            _vagDirChooser = new JSONStorableStringChooser("Vagina Finger Direction", VagDirChoices, "+Y", "Middle & Ring when fingers point along vagina axis");
            RegisterStringChooser(_vagDirChooser);
            CreatePopup(_vagDirChooser, true);
            _vagDirInfoJSON = new JSONStorableString("Vagina Finger Direction Info", "move a hand to the vagina");
            CreateTextField(_vagDirInfoJSON, true);
            _vagPalmDownToleranceJSON = SetupSlider(this,"F0", "Vagina Direction Tolerance [deg]", 40f, 5f, 90f, true);
            MarkSub(SUB_VAGINA);

            MarkSub(SUB_VAGINA);

            _disableFingerControlPossessJSON.storeType = JSONStorableParam.StoreType.Full;
            _disableFingerControlPossessJSON.setCallbackFunction += (bool isChecked) => {
                cleanup();
            };
            RegisterBool(_disableFingerControlPossessJSON);
            CreateToggle(_disableFingerControlPossessJSON, true);
            MarkSub(SUB_GENERAL);

            _enablePossessTitGrabJSON.storeType = JSONStorableParam.StoreType.Full;
            _enablePossessTitGrabJSON.setCallbackFunction += (bool isChecked) => {
                cleanup();
            };
            RegisterBool(_enablePossessTitGrabJSON);
            CreateToggle(_enablePossessTitGrabJSON, true);
            _hand_tit_grasp_amountJSON = SetupSlider(this,"F2", "Hand Tit Grasp Amount", 0.6f, 0.00f, 1.0f, true);
            MarkSub(SUB_TIT);

            _PenisGraspAnyGenderEnabledJSON.storeType = JSONStorableParam.StoreType.Full;
            _PenisGraspAnyGenderEnabledJSON.setCallbackFunction += (bool isChecked) => {
                cleanup();
                syncPersonAtoms();
            };
            RegisterBool(_PenisGraspAnyGenderEnabledJSON);
            CreateToggle(_PenisGraspAnyGenderEnabledJSON, true);

            // grasp: the fingers wrap (Hand Grasp) and the thumb closes with them (Thumb Grasp)
            _handGraspRangeJSON = SetupSlider(this,"F2", "Hand Grasp Range", 0.15f, 0.05f, 1.0f, true);
            _hand_grasp_amountJSON = SetupSlider(this,"F2", "Hand Grasp Amount", 1.0f, 0.00f, 1.0f, true);
            _thumbGraspRangeJSON = SetupSlider(this,"F2", "Thumb Grasp Range", 0.15f, 0.05f, 1.0f, true);

            CreateSpacer(true).height = 20f;

            // thumb out of the way: opens while the hand comes in so the thumb wraps round instead of landing on top
            UIDynamicTextField thumbOutText = CreateTextField(new JSONStorableString("thumbOutOfTheWayText",
                "Thumb out of the way\n" +
                "As the hand approaches, the thumb bends back and swings out so it wraps the shaft instead of landing on it. " +
                "Fully open at Thumb Bend Range, then snaps shut closer than that.\n" +
                "Bend Amount: caps how much it opens. Open Bend / Spread: degrees back / out."
                ), true);
            thumbOutText.height = 180f;
            _thumbBendRangeJSON = SetupSlider(this,"F3", "Thumb Bend Range", 0.045f, 0.0f, 1.0f, true);
            _thumb_Bend_amountJSON = SetupSlider(this,"F2", "Thumb Bend Amount", 0.45f, 0.00f, 1.0f, true);
            // degrees the thumb opens by while the hand comes in for a penis grab (see AddThumbOpen)
            _thumbOpenBendJSON = SetupSlider(this,"F0", "Thumb Open Bend", 60f, 0f, 120f, true);
            _thumbOpenSpreadJSON = SetupSlider(this,"F0", "Thumb Open Spread", 65f, -100f, 100f, true);
            MarkSub(SUB_PENIS);

            _vagHandRangeJSON = SetupSlider(this,"F2", "Vagina Hand Range", 0.27f, 0.05f, 1.0f, true);
            _vagFingeringRangeJSON = SetupSlider(this,"F2", "Vagina Fingering Range", 0.20f, 0.05f, 1.0f, true);
            _vag_fingers_amountJSON = SetupSlider(this,"F2", "Fingering Hand Amount", 0.743f, 0.00f, 1.0f, true);

            Fingering_minmaxJSON = SetupSlider(this,"F2", "Animation Fingering Vagina Amount", 0.5f, 0.0f, 2.0f, true);
            _vag_fingers_speedJSON = SetupSlider(this,"F2", "Fingering animation speed", 3f, 0.00f, 15.0f, true);
            
            _cylinderRadiusAmountJSON = SetupSlider(this,"F3", "Pussy Hands React Radius Amount", 0.16f, 0.0f, 1.0f, true);

            _cylinderHeightAmountJSON = SetupSlider(this,"F3", "Pussy Hands React Height Amount", 0.40f, 0.00f, 1.00f, true);
            MarkSub(SUB_VAGINA);

            TagNewUI(TAB_HANDS);

// RIGHT SIDE
            _lipsSuckEnabledJSON.storeType = JSONStorableParam.StoreType.Full;
            _lipsSuckEnabledJSON.setCallbackFunction += (bool isChecked) => {
                cleanup();
            };
            RegisterBool(_lipsSuckEnabledJSON);
            CreateToggle(_lipsSuckEnabledJSON, true);

            _lips2ndAnimationEnabledJSON.storeType = JSONStorableParam.StoreType.Full;
            _lips2ndAnimationEnabledJSON.setCallbackFunction += (bool isChecked) => {
                cleanup();
            };
            RegisterBool(_lips2ndAnimationEnabledJSON);
            CreateToggle(_lips2ndAnimationEnabledJSON, true);

            _ExtraBJCornerMorphEnabledJSON.storeType = JSONStorableParam.StoreType.Full;
            _ExtraBJCornerMorphEnabledJSON.setCallbackFunction += (bool isChecked) => {
                cleanup();
            };
            RegisterBool(_ExtraBJCornerMorphEnabledJSON);
            CreateToggle(_ExtraBJCornerMorphEnabledJSON, true);

            _ExtraBJBulgeMorphEnabledJSON.storeType = JSONStorableParam.StoreType.Full;
            _ExtraBJBulgeMorphEnabledJSON.setCallbackFunction += (bool isChecked) => {
                cleanup();
            };
            RegisterBool(_ExtraBJBulgeMorphEnabledJSON);
            CreateToggle(_ExtraBJBulgeMorphEnabledJSON, true);

            _TonguePlayEnabledJSON.storeType = JSONStorableParam.StoreType.Full;
            _TonguePlayEnabledJSON.setCallbackFunction += (bool isChecked) => {
                cleanup();
            };
            RegisterBool(_TonguePlayEnabledJSON);
            CreateToggle(_TonguePlayEnabledJSON, true);

            _mouthOpenRangeJSON = SetupSlider(this,"F2", "Mouth Open Range", 0.23f, 0.05f, 1.0f, true);
            _suckRangeJSON = SetupSlider(this,"F2", "Start Suck Range", 0.18f, 0.00f, 1.0f, true);

            _TongueLickRangePointEnabledJSON.storeType = JSONStorableParam.StoreType.Full;
            _TongueLickRangePointEnabledJSON.setCallbackFunction += (bool isChecked) => {
                cleanup();
            };
            RegisterBool(_TongueLickRangePointEnabledJSON);
            CreateToggle(_TongueLickRangePointEnabledJSON, true);

            _tonguePenisLickRangeJSON = SetupSlider(this,"F2", "Start Tongue penis lick Range", 0.13f, 0.00f, 1.0f, true);

            _tongueNippleLickRangeJSON = SetupSlider(this,"F3", "Start Tongue nipple lick Range", 0.025f, 0.000f, 1.0f, false);

            _tongueMouthKissRangeJSON = SetupSlider(this,"F3", "Start Tongue Mouth kiss Range", 0.035f, 0.000f, 1.0f, false);

            Mouth_Open_Wide_Amount_JSON = SetupSlider(this,"F2", "Mouth Open Wide amount", 1f, 0.0f, 2.0f, true);
            BJ_DX_Mouth_Suck_Shape_1_AMOUNT_JSON = SetupSlider(this,"F2", "BJ suck amount", 0.7f, 0.0f, 2.0f, true);
            lips_close_amountJSON = SetupSlider(this,"F2", "Lips closed amount", -0.5f, -2.0f, 1.0f, true);

            BJ_DX_Mouth_Suck_Shape_2_minmaxJSON = SetupSlider(this,"F2", "Lips dynamic suck Amount", 0.3f, 0.0f, 2.0f, true);
            Tongue_in_out_minmaxJSON = SetupSlider(this,"F2", "Tongue in/out dynamic Amount", 1.5f, 0.0f, 5.0f, true);
            Tongue_side_minmaxJSON = SetupSlider(this,"F2", "Tongue side to side dynamic Amount", 1.0f, 0.0f, 2.0f, true);

            _BJ_DX_Mouth_Suck_Shape_2_speedJSON = SetupSlider(this,"F2", "BJ animation speed", 3.0f, 0.00f, 5.0f, true);
            _BJ_tongue_in_out_speedJSON = SetupSlider(this,"F2", "BJ Tongue in out speed", 1.0f, 0.00f, 5.0f, true);
            _cock_lick_speedJSON = SetupSlider(this,"F2", "BJ cock lick speed", 6.5f, 0.00f, 10.0f, true);
            _vagina_lick_speedJSON = SetupSlider(this,"F2", "Vagina lick speed", 3.0f, 0.00f, 5.0f, true);
            _vagina_tongue_in_out_speedJSON = SetupSlider(this,"F2", "Vagina tongue in/out speed", 1.0f, 0.00f, 5.0f, true);
            _kiss_tongue_in_out_speedJSON = SetupSlider(this,"F2", "Kiss tongue in/out speed", 1.0f, 0.00f, 5.0f, true);
            _kiss_tongue_bend_speedJSON = SetupSlider(this,"F2", "Kiss tongue bend speed", 3.0f, 0.00f, 5.0f, true);
            TagNewUI(TAB_LIPS);
            MarkSub(SUB_GENERAL);

            // TIT FUCK TAB
            text = CreateTextField(new JSONStorableString("text",
                "Enable Tit Fuck morph\n" +
                "Will only activate if both female hands are near nipples and " +
                "Penis between breasts - reduces the further away any of those 3 are"
                ), false);
            text.height = 165f;

            _titFuckEnabledJSON.storeType = JSONStorableParam.StoreType.Full;
            _titFuckEnabledJSON.setCallbackFunction += (bool isChecked) => {
                cleanup();
            };
            RegisterBool(_titFuckEnabledJSON);
            CreateToggle(_titFuckEnabledJSON, false);

            _ChestTFAmountJSON = SetupSlider(this,"F2", "Tit Fuck Amount", 0.71f, 0.00f, 1.0f, false);
            _ChestTFRangeJSON = SetupSlider(this,"F2", "Tit Fuck Range", 0.27f, 0.00f, 1.0f, false);
            TagNewUI(TAB_TITFUCK);
            MarkSub(SUB_GENERAL);

            _idle_fingers_speedJSON = SetupSlider(this,"F2", "Idle finger speed", 4.0f, 0.00f, 10.0f, true);
            _idle_fingers_bend_amountJSON = SetupSlider(this,"F2", "Idle finger bend amount", 0.1f, 0.00f, 1.0f, true);
            _idle_fingers_move_amountJSON = SetupSlider(this,"F2", "Idle finger move amount", 0.3f, 0.00f, 1.0f, true);
            _idleThumbVariationJSON = SetupSlider(this,"F2", "Idle thumb move amount (x finger move)", 1.0f, 0.00f, 3.0f, true);

            _return_to_zero_speedJSON = SetupSlider(this,"F2", "Return to zero speed", 0.02f, 0.00f, 1.0f, true);
            MarkSub(SUB_GENERAL);

            DildoOffsetJSON = SetupSlider(this,"F2", "Dildo Offset", -0.02f, -0.5f, 0.5f, true);
            MarkSub(SUB_PENIS);

            _morpheChangeRangeJSON = SetupSlider(this,"F2", "Morphe Range of Change", 0.04f, 0.001f, 0.1f, true);
            MarkSub(SUB_GENERAL);

            _morpheNippleChangeRangeJSON = SetupSlider(this,"F3", "Morphe Range Nipple", 0.015f, 0.001f, 0.100f, true);
            MarkSub(SUB_TIT);

            _minTargetDistanceJSON = SetupSlider(this,"F2", "Min Target Distance [cm]", 25f, 0f, 100f, true);

            CreateSpacer(true).height = 20f;

            _handOffsetXJSON = SetupSlider(this,"F2", "Hand Targeting Offset X [cm]", 7f, -10f, 10f, true);
            _handOffsetYJSON = SetupSlider(this,"F2", "Hand Targeting Offset Y [cm]", -1.6f, -10f, 10f, true);
            _handOffsetZJSON = SetupSlider(this,"F2", "Hand Targeting Offset Z [cm]", 2f, -10f, 10f, true);

            CreateSpacer(true).height = 20f;

            MarkSub(SUB_GENERAL);
            TagNewUI(TAB_HANDS);
            _mouthOffsetXJSON = SetupSlider(this,"F2", "Mouth Targeting Offset X [cm]", 0f, -10f, 10f, false);
            _mouthOffsetYJSON = SetupSlider(this,"F2", "Mouth Targeting Offset Y [cm]", -1.5f, -10f, 10f, false);
            _mouthOffsetZJSON = SetupSlider(this,"F2", "Mouth Targeting Offset Z [cm]", 0f, -10f, 10f, false);

            CreateSpacer(false).height = 20f;
            CreateSpacer(true).height = 20f;

            MarkSub(SUB_GENERAL);
            TagNewUI(TAB_LIPS);
            _VaginaOffsetXJSON = SetupSlider(this,"F2", "Vagina Targeting Offset X [cm]", 0f, -10f, 10f, true);
            _VaginaOffsetYJSON = SetupSlider(this,"F2", "Vagina Targeting Offset Y [cm]", -2f, -10f, 10f, true);
            _VaginaOffsetZJSON = SetupSlider(this,"F2", "Vagina Targeting Offset Z [cm]", 0f, -10f, 10f, true);

            CreateSpacer(true).height = 20f;

            MarkSub(SUB_VAGINA);
            TagNewUI(TAB_HANDS);
            _toeOffsetXJSON = SetupSlider(this,"F2", "Toe Targeting Offset X [cm]", 0f, -10f, 10f, false);
            _toeOffsetYJSON = SetupSlider(this,"F2", "Toe Targeting Offset Y [cm]", 0f, -10f, 10f, false);
            _toeOffsetZJSON = SetupSlider(this,"F2", "Toe Targeting Offset Z [cm]", 5.5f, -10f, 10f, false);

            CreateSpacer(false).height = 20f;
            CreateSpacer(true).height = 20f;

            MarkSub(SUB_GENERAL);
            TagNewUI(TAB_LIPS);
            // chest offsets belong to the Tit Fuck tab (the tit fuck measures the penis against this point)
            CreateSpacer(false).height = 20f;
            _chestOffsetXJSON = SetupSlider(this,"F2", "Chest Targeting Offset X [cm]", 0f, -10f, 10f, false);
            _chestOffsetYJSON = SetupSlider(this,"F2", "Chest Targeting Offset Y [cm]", 9f, -20f, 20f, false);
            _chestOffsetZJSON = SetupSlider(this,"F2", "Chest Targeting Offset Z [cm]", 12f, -20f, 20f, false);
            TagNewUI(TAB_TITFUCK);
            MarkSub(SUB_GENERAL);

            // testes grasp: its own ranges / amount (the nipple grip keeps using Hand Grasp Range + Hand Tit Grasp Amount)
            _testesGraspRangeJSON = SetupSlider(this,"F2", "Testes Hand Grasp Range", 0.15f, 0.05f, 1.0f, true);
            _testesGraspAmountJSON = SetupSlider(this,"F2", "Testes Hand Grasp Amount", 0.6f, 0.00f, 1.0f, true);
            _testesThumbGraspRangeJSON = SetupSlider(this,"F2", "Testes Thumb Grasp Range", 0.15f, 0.05f, 1.0f, true);

            CreateSpacer(true).height = 20f;

            _testesOffsetXJSON = SetupSlider(this,"F2", "Testes Targeting Offset X [cm]", 0f, -10f, 10f, true);
            _testesOffsetYJSON = SetupSlider(this,"F2", "Testes Targeting Offset Y [cm]", -2f, -20f, 20f, true);
            _testesOffsetZJSON = SetupSlider(this,"F2", "Testes Targeting Offset Z [cm]", 0f, -20f, 20f, true);

            CreateSpacer(true).height = 20f;

            MarkSub(SUB_TESTES);   // testes offsets

            // FINGER BONE TUNING
            // The pose angles of all poses are saved together in one hidden string; the sliders below only show the pose picked in the chooser.
            _fingerPoseDataJSON = new JSONStorableString("Finger Pose Data", SerializePoseData());
            _fingerPoseDataJSON.storeType = JSONStorableParam.StoreType.Full;
            _fingerPoseDataJSON.setCallbackFunction += OnPoseDataChanged;
            RegisterString(_fingerPoseDataJSON);

            _fingerCloseSpeedJSON = SetupSlider(this,"F1", "Finger close speed [deg/frame]", 8f, 0.5f, 30f, true);


            MarkSub(SUB_GENERAL);   // close speed

            // one finger pose editor per pose, each under the sub tab it belongs to (vagina fingering has a vertical and a horizontal pose)
            BuildPoseEditor(POSE_PENIS);
            MarkSub(SUB_PENIS);
            BuildPoseEditor(POSE_TIT);
            MarkSub(SUB_TIT);
            BuildPoseEditor(POSE_TESTES);
            MarkSub(SUB_TESTES);
            BuildPoseEditor(POSE_IDLE);
            MarkSub(SUB_GENERAL);
            BuildPoseEditor(POSE_VAG_VERTICAL);
            MarkSub(SUB_VAGINA);

            LoadPoseIntoSliders();

            text = CreateTextField(new JSONStorableString("fingerTuneText",
                "Finger bone tuning\n" +
                "Fingers are driven by the hand's finger joints (degrees). All angles are for 100% of the pose.\n\n" +
                "Each pose is edited on its own tab:\n" +
                "Penis Grab tab = Penis Grip: used for a penis / dildo. Fingers close with distance, the thumb follows its own range.\n" +
                "Tit Grab tab = Nipple Grip, Testes tab = Testes Grip: the thumb closes with the fingers.\n" +
                "General tab (below the settings) = Idle: the angles are the resting angles of a still hand (Test Hold at 1.0 shows exactly them). " +
                "The idle move amounts then vary them +/- over time, a still hand curls a little more and a moving hand relaxes by half. " +
                "Set 'Idle thumb move amount' to 0 for a fixed thumb.\n\n" +
                "How to tune: set 'Finger Test Hold' on that pose's tab to Right / Left / Both to force the pose onto a hand, " +
                "move the sliders until the shape looks right (the test amounts only affect the hold), then press 'Log Pose Values' and copy the message-log text.\n\n" +
                "Vagina tab = Vagina fingering: Middle & Ring is used while the fingers point along the axis picked in 'Vagina Finger Direction' (axes of the vagina itself, within 'Vagina Direction Tolerance'; the text below the dropdown shows which axis the fingers point along now), otherwise Index & Middle (tick 'Swap Vagina Poses' to reverse this) and the 'Vagina Pose To Edit' chooser picks which of them the sliders below edit. Fingering Hand Amount caps it, the animation settings curl the fingers further and back."
                ), true);
            text.height = 520f;

            MarkSub(SUB_GENERAL);   // finger tuning

            // chest + testes offsets and the finger tuning panel above belong to the Hands tab
            TagNewUI(TAB_HANDS);

            // SETTINGS TAB: presets (every plugin property except the ones kept in config.cfg), then a text readout of the finger poses, hand settings and the live state of every hand
            UIDynamicButton savePresetButton = CreateButton("Save Preset", false);
            savePresetButton.button.onClick.AddListener(SavePresetDialog);
            UIDynamicButton loadPresetButton = CreateButton("Load Preset", false);
            loadPresetButton.button.onClick.AddListener(LoadPresetDialog);
            UIDynamicButton resetDefaultsButton = CreateButton("Reset To Defaults", false);
            resetDefaultsButton.button.onClick.AddListener(ResetToDefaults);

            UIDynamicButton refreshReadoutButton = CreateButton("Refresh Readout", false);
            refreshReadoutButton.button.onClick.AddListener(RefreshDebugReadout);

            _debugLiveJSON = new JSONStorableBool("Debug Live Update", false);
            CreateToggle(_debugLiveJSON, false);

            UIDynamicButton copyReadoutButton = CreateButton("Copy Readout To Clipboard", false);
            copyReadoutButton.button.onClick.AddListener(() => {
                RefreshDebugReadout();
                GUIUtility.systemCopyBuffer = _debugTextJSON.val;
                SuperController.LogMessage("DiviningLipsAndHands: readout copied to the clipboard");
            });

            UIDynamicButton logReadoutButton = CreateButton("Log Readout To Message Log", false);
            logReadoutButton.button.onClick.AddListener(() => {
                RefreshDebugReadout();
                SuperController.LogMessage(_debugTextJSON.val);
            });

            // show where each hand is measuring from and which target it has chosen (works for every person in the scene)
            _showRHandTargetJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterBool(_showRHandTargetJSON);
            CreateToggle(_showRHandTargetJSON, false);
            _showLHandTargetJSON.storeType = JSONStorableParam.StoreType.Full;
            RegisterBool(_showLHandTargetJSON);
            CreateToggle(_showLHandTargetJSON, false);
            UIDynamicTextField targetLegend = CreateTextField(new JSONStorableString("handTargetLegend",
                "Hand target markers: the white sphere is the point the hand measures its distance from. " +
                "A line then runs to the chosen target, shown as a coloured sphere: " +
                "red = penis (nearest point on the shaft), orange = testes, pink = nipple, purple = vagina, blue = hip. " +
                "Only the white sphere shows when the hand has no target."), false);
            targetLegend.height = 230f;

            _debugTextJSON = new JSONStorableString("Debug Readout", "");
            UIDynamicTextField debugText = CreateTextField(_debugTextJSON, true);
            debugText.height = 1000f;

            TagNewUI(TAB_DEBUG);
            SetTab(TAB_HANDS);

            StartCoroutine(WaitForLoadingComplete());
        }
        catch (Exception e)
        {
            SuperController.LogError($"{nameof(DiviningLipsAndHands)}.{nameof(Init)}: {e}");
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
            try
            {
                SetTab(TAB_HANDS); // scene restore can leave other tabs' elements visible, always start on Hands
                check_if_to_run();
                syncPersonAtoms();
            }
            catch (Exception e)
            {
                SuperController.LogError($"{nameof(DiviningLipsAndHands)}.{nameof(WaitForLoadingComplete)}: {e}");
            }
        }

        private void OnSceneLoaded()
        {
            try {
                isSceneLoaded=true;
                check_if_to_run();
                syncPersonAtoms();
            }
            catch (Exception e) {
                SuperController.LogError("Exception caught in OnSceneLoaded: " + e);
            }
        }

        private void OnAtomUIDsChanged(List<string> atomUIDs)
        {
            try {
                if (!isSceneLoaded) return;
                var sctrl = SuperController.singleton;
                if (sctrl.isLoading) return;

                //check_if_to_run();
                syncPersonAtoms();
            }
            catch (Exception e) {
                SuperController.LogError("Exception caught in OnAtomUIDsChanged: " + e);
            }
        }


    public void OnEnable()
    {
        try
        {
            syncPersonAtoms();
            //SuperController.LogMessage($"{nameof(DiviningLipsAndHands)} enabled");
        }
        catch (Exception e)
        {
            SuperController.LogError($"{nameof(DiviningLipsAndHands)}.{nameof(OnEnable)}: {e}");
        }
    }

    protected void SetAllowPossessFingerControl(Atom atom, string controlId, bool allow)
    {
        JSONStorable control = atom.GetStorableByID(controlId);
        if (control == null) return;
        JSONStorableBool param = control.GetBoolJSONParam("allowPossessFingerControl");
        if (param != null) param.val = allow;
    }

    protected static void ZeroMorph(DAZMorph morph)
    {
        if (morph != null) morph.morphValue = 0f;
    }

    // force: also run while this copy is not the active one (used right after it was switched off)
    public void cleanup(bool force = false)
    {
        // a copy that is not running owns nothing: leave the fingers / morphs to the copy that is
        if (!running_plugin && !force) return;
        foreach (PersonInfo personInfo in ListOfPersonAtoms)
        {
            // atom may have been removed since the last sync
            if (personInfo.PersonAtom == null) continue;
            if (personInfo.PersonAtom.type == "Person")
            {
                // give finger control back, it is only withheld while a hand is targeting something
                SetAllowPossessFingerControl(personInfo.PersonAtom, "RightHandControl", true);
                SetAllowPossessFingerControl(personInfo.PersonAtom, "LeftHandControl", true);

                // fingers are bone driven now: hand the finger joints back to VaM's own finger mode
                DisengageFingers(personInfo.fingersR);
                DisengageFingers(personInfo.fingersL);
                // remove the debug markers too (they are redrawn on the next frame if their toggles are on)
                DestroyHandPreview(personInfo.fingersR);
                DestroyHandPreview(personInfo.fingersL);



                ZeroMorph(personInfo.Mouth_Wide_Open);
                ZeroMorph(personInfo.BJ_DX_Mouth_Open_Shape);
                ZeroMorph(personInfo.BJ_DX_Mouth_Suck_Shape_1);
                ZeroMorph(personInfo.BJ_DX_Mouth_Suck_Shape_2);
                ZeroMorph(personInfo.BJ_DX_Kiss_2);

                ZeroMorph(personInfo.BJ_DX_Mouth_Corner_Depth_L);
                ZeroMorph(personInfo.BJ_DX_Mouth_Corner_Depth_R);
                ZeroMorph(personInfo.BJ_DX_Cheek_Corner_Bulge_L);
                ZeroMorph(personInfo.BJ_DX_Cheek_Corner_Bulge_R);

                ZeroMorph(personInfo.BJ_DX_Mouth_Corner_Height_L);
                ZeroMorph(personInfo.BJ_DX_Mouth_Corner_Height_R);
                ZeroMorph(personInfo.BJ_DX_Cheek_Corner_Width_L);
                ZeroMorph(personInfo.BJ_DX_Cheek_Corner_Width_R);

                ZeroMorph(personInfo.Tongue_In_Out);
                ZeroMorph(personInfo.Tongue_Side_Side);
                ZeroMorph(personInfo.Tongue_Bend);
                ZeroMorph(personInfo.Tongue_Narrow_Wide);
                ZeroMorph(personInfo.Tongue_Thickness);

                if (personInfo.IsFemale)
                {
                    ZeroMorph(personInfo.Lips_Close);
                    ZeroMorph(personInfo.Lip_Bottom_UP);
                    ZeroMorph(personInfo.TJ15);
                    ZeroMorph(personInfo.TJ334);
                }
            }
        }
    }

    public void OnDisable()
    {
        try
        {
            cleanup();
            //SuperController.LogMessage($"{nameof(DiviningLipsAndHands)} disabled");
        }
        catch (Exception e)
        {
            SuperController.LogError($"{nameof(DiviningLipsAndHands)}.{nameof(OnDisable)}: {e}");
        }
    }

    public void OnDestroy()
    {
        try
        {
            // unsubscribe, otherwise SuperController keeps this destroyed script alive and keeps calling into it
            if (SuperController.singleton != null)
            {
                SuperController.singleton.onSceneLoadedHandlers -= OnSceneLoaded;
                SuperController.singleton.onAtomUIDsChangedHandlers -= OnAtomUIDsChanged;
            }
            cleanup();
            // drop references to atoms/components so removed atoms can be collected
            ListOfPersonAtoms.Clear();
            potentialRHandTarget = potentialRHandTIPTarget = null;
            potentialLHandTarget = potentialLHandTIPTarget = null;
            potentialMouthTarget = potentialChestTarget = null;
            //SuperController.LogMessage($"{nameof(DiviningLipsAndHands)} destroyed");
        }
        catch (Exception e)
        {
            SuperController.LogError($"{nameof(DiviningLipsAndHands)}.{nameof(OnDestroy)}: {e}");
        }
    }


    public Vector3 GetOffset(string targetType)
    {
        if (targetType == "Chest")
        {
            GetOffsetValue = new Vector3( _chestOffsetXJSON.val, _chestOffsetYJSON.val, _chestOffsetZJSON.val);
        }
        else if (targetType == "rHand")
        {
            GetOffsetValue = new Vector3(_handOffsetXJSON.val, _handOffsetYJSON.val, _handOffsetZJSON.val);
        }
        else if (targetType == "lHand")
        {
            // swap x axis for left hand
            GetOffsetValue = new Vector3(-_handOffsetXJSON.val, _handOffsetYJSON.val, _handOffsetZJSON.val);
        }
        else if (targetType == "Mouth")
        {
            GetOffsetValue = new Vector3( _mouthOffsetXJSON.val, _mouthOffsetYJSON.val, _mouthOffsetZJSON.val);
        }
        else if (targetType == "Vagina")
        {
            GetOffsetValue = new Vector3( _VaginaOffsetXJSON.val, _VaginaOffsetYJSON.val, _VaginaOffsetZJSON.val);
        }
        else if (targetType == "Toe")
        {
            GetOffsetValue = new Vector3( _toeOffsetXJSON.val, _toeOffsetYJSON.val, _toeOffsetZJSON.val);
        }
        else if (targetType == "Testes")
        {
            GetOffsetValue = new Vector3( _testesOffsetXJSON.val, _testesOffsetYJSON.val, _testesOffsetZJSON.val);
        }

        return GetOffsetValue * 0.01f; // cm to m
    }

    public float DistanceNearsetBetweenLine(Vector3 target, Vector3 Postion1, Vector3 Postion2)
    {
        //ensure dildo has a direction
        Postion1 += new Vector3(0f,0.0001f,0.0f);
        yzDirection = (Postion2 - Postion1).normalized; // the direction of the line between Y and Z
        xToY = Postion1 - target; // vector from X to Y
        projection = Vector3.ProjectOnPlane(xToY, yzDirection); // projection of xToY onto the plane perpendicular to yzDirection
        return projection.magnitude; // the distance between X and the nearest point on the line
    }

    public string CheckAlignment(Transform firstTransform, Transform secondTransform)
    {
        rotationDifference = Quaternion.Inverse(firstTransform.rotation) * (secondTransform.rotation * Quaternion.Euler(0, 90, 90));
        eulerDifference = rotationDifference.eulerAngles;

        angleDifference = eulerDifference.x;
        if (angleDifference > 180f)
            angleDifference -= 360f;

        if (Mathf.Abs(angleDifference) < alignmentThreshold || Mathf.Abs(angleDifference - 180f) < alignmentThreshold)
        {
            return (IsVagSwapped() ? "vertical" : "horizontal");
        }
        else
        {
            return (IsVagSwapped() ? "horizontal" : "vertical");
        }
    }

    protected Dictionary<Atom, Transform> _hipControlCache= new Dictionary<Atom, Transform>();

    // the body's forward direction (hip control), cached per person
    protected bool TryGetOwnerForward(Atom owner, out Vector3 forward)
    {
        Vector3 up;
        return TryGetOwnerAxes(owner, out forward, out up);
    }

    // the body's forward and up (head direction) in world space
    protected bool TryGetOwnerAxes(Atom owner, out Vector3 forward, out Vector3 up)
    {
        forward = Vector3.forward;
        up = Vector3.up;
        if (owner == null) return false;
        Transform hip;
        if (!_hipControlCache.TryGetValue(owner, out hip) || hip == null)
        {
            hip = null;
            foreach (FreeControllerV3 fc in owner.freeControllers)
            {
                if (fc != null && fc.name == "hipControl") { hip = fc.transform; break; }
            }
            _hipControlCache[owner] = hip;
        }
        if (hip == null) return false;
        forward = hip.forward;
        up = hip.up;
        return true;
    }

    // Which vagina fingering pose a hand uses. Reference is the vagina trigger's own rotation only (no world / hip / feet).
    // With 'Vagina Finger Direction' set to an axis, Middle & Ring ("horizontal") is used while the fingers point along that
    // axis of the trigger (within the tolerance), otherwise Index & Middle ("vertical"); 'Swap Vagina Poses' reverses it.
    // "Off" (or missing finger bones) uses the hand-rotation check in CheckAlignment.
    protected string PickVaginaStyle(FingerHand hand, Component handControl, Transform vaginaTransform, Atom vaginaOwner)
    {
        Vector3 fingerDir, palmNormal;
        if (hand == null || vaginaTransform == null || !hand.GetPalmAxes(out fingerDir, out palmNormal))
            return CheckAlignment(handControl.transform, vaginaTransform);

        Vector3 local = vaginaTransform.InverseTransformDirection(fingerDir);
        if (_vagDirInfoJSON != null)
        {
            // which axis of the vagina the fingers point along right now, so the right dropdown value can be found
            float ax = Mathf.Abs(local.x), ay = Mathf.Abs(local.y), az = Mathf.Abs(local.z);
            string nearest = ax >= ay && ax >= az ? (local.x >= 0 ? "+X" : "-X") : (ay >= az ? (local.y >= 0 ? "+Y" : "-Y") : (local.z >= 0 ? "+Z" : "-Z"));
            _vagDirInfoJSON.val = (hand.isRight ? "R" : "L") + " fingers point along vagina " + nearest + "   (x " + local.x.ToString("F2") + ", y " + local.y.ToString("F2") + ", z " + local.z.ToString("F2") + ")";
        }

        string choice = _vagDirChooser == null ? "" : _vagDirChooser.val;
        if (string.IsNullOrEmpty(choice) || choice.Length != 2)
            return CheckAlignment(handControl.transform, vaginaTransform);

        float sign = choice[0] == '-' ? -1f : 1f;
        Vector3 axis = choice[1] == 'X' ? Vector3.right : (choice[1] == 'Y' ? Vector3.up : Vector3.forward);
        bool middleRing = Vector3.Angle(local, axis * sign) <= _vagPalmDownToleranceJSON.val;
        if (IsVagSwapped()) middleRing = !middleRing;
        return middleRing ? "horizontal" : "vertical";
    }

    // the pose an editor slot currently edits: the single vagina editor follows the "Vagina Pose To Edit" chooser
    protected int EditPose(int slot)
    {
        return slot == POSE_VAG_VERTICAL ? (_vagFingeringChooser != null && _vagFingeringChooser.val == "Middle & Ring" ? POSE_VAG_HORIZONTAL : POSE_VAG_VERTICAL) : slot;
    }

    protected bool IsVagSwapped()
    {
        // "F1 Horizontal F2 Vertical" is the value older scenes saved
        return _vagSwapPosesJSON.val;
    }

    public float MorphAmount(float potentialTargetDistance, float Range, float changeRange )
    {
        // 1 at the range distance, falling to 0 at one change range either side
        return Mathf.Clamp01(1f - Mathf.Abs(potentialTargetDistance - Range) / changeRange);
    }
    
    public void DoTimerTicks()
    {
        //BJ
        if (Mathf.PingPong(BJ_timer, 1f) < 0.1f)
        {
            // Pause for the specified duration
            BJ_DX_Mouth_Suck_Shape_2_speed = UnityEngine.Random.Range(0.5f, _BJ_DX_Mouth_Suck_Shape_2_speedJSON.val);
        }
        BJ_timer += Time.deltaTime * BJ_DX_Mouth_Suck_Shape_2_speed;
        BJ_lerpValue = Mathf.Lerp(0.0f, BJ_DX_Mouth_Suck_Shape_2_minmaxJSON.val + nipple_suck_animation_offset, Mathf.PingPong(BJ_timer, 1f));
        
        //Tongue
        if (Mathf.PingPong(Tongue_timer2, 10f) < 0.1f)
        {
            // Pause for the specified duration
            isMovingForward = UnityEngine.Random.value < forwardBackwardRatio;
            if (isMovingForward)
            {
                Tongue_speed = UnityEngine.Random.Range(2.0f, _cock_lick_speedJSON.val);
                Tongue_speed2 = UnityEngine.Random.Range(2.0f, _cock_lick_speedJSON.val);
            } else {
                Tongue_speed = -UnityEngine.Random.Range(2.0f, _cock_lick_speedJSON.val);
                Tongue_speed2 = UnityEngine.Random.Range(2.0f, _cock_lick_speedJSON.val);
            }
        }

        Tongue_timer += Time.deltaTime * Tongue_speed;
        Tongue_timer2 += Time.deltaTime * Tongue_speed2;

        // Calculate the position on the circle using x and y values
        Tongue_lerpValue = Mathf.Cos(Tongue_timer);
        Tongue_lerpValue2 = Mathf.Sin(Tongue_timer);
         //Adjust Tongue_lerpValue2 as proportions not the same
        proportion = Mathf.InverseLerp(-1f, 1f, Tongue_lerpValue2);
        Tongue_lerpValue2 = Mathf.Lerp(-0.4f, 0.4f, proportion);


        if (Mathf.PingPong(Tongue_timer2, 10f) < 0.1f)
        {
            // Pause for the specified duration
            isMovingForward = UnityEngine.Random.value < forwardBackwardRatio;
            if (isMovingForward)
            {
                Kissing_speed = UnityEngine.Random.Range(2.0f, _kiss_tongue_bend_speedJSON.val);
            } else {
                Kissing_speed = -UnityEngine.Random.Range(2.0f, _kiss_tongue_bend_speedJSON.val);
            }
        }
        Kissing_timer += Time.deltaTime * Kissing_speed;

        // Calculate the position on the circle using x and y values
        Kissing_lerpValue = Mathf.Cos(Kissing_timer);
        Kissing_lerpValue2 = Mathf.Sin(Kissing_timer);
         //Adjust Tongue_lerpValue2 as proportions not the same
        proportion = Mathf.InverseLerp(-1f, 1f, Kissing_lerpValue2);
        Kissing_lerpValue2 = Mathf.Lerp(-0.4f, 0.4f, proportion);

        //Tongue in out
        if (Mathf.PingPong(Tongue_inout_timer, 1f) < 0.1f)
        {
            // Pause for the specified duration
            Tongue_inout_speed = UnityEngine.Random.Range(0.5f, _BJ_tongue_in_out_speedJSON.val);
        }
        Tongue_inout_timer += Time.deltaTime * Tongue_inout_speed;
        Tongue_inout_lerpValue = Mathf.Lerp(0.5f, Tongue_in_out_minmaxJSON.val, Mathf.PingPong(Tongue_inout_timer, 1f));


        //fingers
        if (Mathf.PingPong(fingers_timer, 0.5f) < 0.1f)
        {
            // Pause for the specified duration
            fingers_speed = UnityEngine.Random.Range(0.5f, _vag_fingers_speedJSON.val);
        }
        fingers_timer += Time.deltaTime * fingers_speed;
        fingers_lerpValue = Mathf.Lerp(0f, Fingering_minmaxJSON.val, Mathf.PingPong(fingers_timer, 1f))*2;

        // keep the timers bounded: float precision degrades (animation gets choppy) after hours of runtime.
        // Each period below is a multiple of the matching PingPong/Cos/Sin period so the animation stays continuous.
        BJ_timer = Mathf.Repeat(BJ_timer, 2f);
        Tongue_inout_timer = Mathf.Repeat(Tongue_inout_timer, 2f);
        fingers_timer = Mathf.Repeat(fingers_timer, 2f);
        Tongue_timer2 = Mathf.Repeat(Tongue_timer2, 20f);
        Tongue_timer = Mathf.Repeat(Tongue_timer, 2f * Mathf.PI);
        Kissing_timer = Mathf.Repeat(Kissing_timer, 2f * Mathf.PI);
    }

    public float DoMorphValue(float morph_amount, float max_amount)
    {
        return max_amount < 0 ? Mathf.Clamp(-morph_amount, max_amount, 0f) : Mathf.Clamp(morph_amount, 0f, max_amount);
    }

    public float DoMorphToZeroValue(float morph_amount)
    {
        // step towards zero from either side without overshooting (previously went slightly negative, and negative values never decayed)
        float step = _return_to_zero_speedJSON.val;
        if (morph_amount > 0f) return Mathf.Max(0f, morph_amount - step);
        if (morph_amount < 0f) return Mathf.Min(0f, morph_amount + step);
        return morph_amount;
    }

    protected void DecayMouthMorphs(ref PersonInfo p)
    {
        if (_lipsSuckEnabledJSON.val)
        {
            p.Mouth_Wide_Open.morphValue = DoMorphToZeroValue(p.Mouth_Wide_Open.morphValue);
            p.BJ_DX_Mouth_Open_Shape.morphValue = DoMorphToZeroValue(p.BJ_DX_Mouth_Open_Shape.morphValue);
            p.BJ_DX_Mouth_Suck_Shape_1.morphValue = DoMorphToZeroValue(p.BJ_DX_Mouth_Suck_Shape_1.morphValue);
            if (_ExtraBJBulgeMorphEnabledJSON.val)
            {
                p.BJ_DX_Cheek_Corner_Bulge_L.morphValue = DoMorphToZeroValue(p.BJ_DX_Cheek_Corner_Bulge_L.morphValue);
                p.BJ_DX_Cheek_Corner_Bulge_R.morphValue = DoMorphToZeroValue(p.BJ_DX_Cheek_Corner_Bulge_R.morphValue);
            }
            if (_ExtraBJCornerMorphEnabledJSON.val)
            {
                p.BJ_DX_Mouth_Corner_Depth_L.morphValue = DoMorphToZeroValue(p.BJ_DX_Mouth_Corner_Depth_L.morphValue);
                p.BJ_DX_Mouth_Corner_Depth_R.morphValue = DoMorphToZeroValue(p.BJ_DX_Mouth_Corner_Depth_R.morphValue);
                p.BJ_DX_Mouth_Corner_Height_L.morphValue = DoMorphToZeroValue(p.BJ_DX_Mouth_Corner_Height_L.morphValue);
                p.BJ_DX_Mouth_Corner_Height_R.morphValue = DoMorphToZeroValue(p.BJ_DX_Mouth_Corner_Height_R.morphValue);
                p.BJ_DX_Cheek_Corner_Width_L.morphValue = DoMorphToZeroValue(p.BJ_DX_Cheek_Corner_Width_L.morphValue);
                p.BJ_DX_Cheek_Corner_Width_R.morphValue = DoMorphToZeroValue(p.BJ_DX_Cheek_Corner_Width_R.morphValue);
            }
            if (p.IsFemale)
            {
                p.Lips_Close.morphValue = DoMorphToZeroValue(p.Lips_Close.morphValue);
                p.Lip_Bottom_UP.morphValue = DoMorphToZeroValue(p.Lip_Bottom_UP.morphValue);
            }
        }
        if (_lips2ndAnimationEnabledJSON.val)
        {
            p.BJ_DX_Mouth_Suck_Shape_2.morphValue = DoMorphToZeroValue(p.BJ_DX_Mouth_Suck_Shape_2.morphValue);
            p.BJ_DX_Kiss_2.morphValue = DoMorphToZeroValue(p.BJ_DX_Kiss_2.morphValue);
        }
        if (_TonguePlayEnabledJSON.val)
        {
            p.Tongue_Side_Side.morphValue = DoMorphToZeroValue(p.Tongue_Side_Side.morphValue);
            p.Tongue_Bend.morphValue = DoMorphToZeroValue(p.Tongue_Bend.morphValue);
            p.Tongue_In_Out.morphValue = DoMorphToZeroValue(p.Tongue_In_Out.morphValue);
            p.Tongue_Thickness.morphValue = DoMorphToZeroValue(p.Tongue_Thickness.morphValue);
            p.Tongue_Narrow_Wide.morphValue = DoMorphToZeroValue(p.Tongue_Narrow_Wide.morphValue);
        }
    }

    ///////////////////////
    // FINGER BONE ENGINE
    ///////////////////////

    // Creates the editor for one pose: its angle sliders, log / reset buttons and a test hold that forces the pose onto a hand
    // regardless of distance, so the shape can be tuned in place.
    protected void BuildPoseEditor(int pose)
    {
        UIDynamicTextField header = CreateTextField(new JSONStorableString("poseHeader" + pose, pose == POSE_VAG_VERTICAL ? "Finger pose: Vagina fingering - edits the style picked in 'Vagina Fingering' (degrees at 100%)" : "Finger pose: " + PoseNames[pose] + " (degrees at 100%)"), false);
        header.height = 60f;

        _poseSliders[pose] = new JSONStorableFloat[POSE_PARAMS];
        for (int i = 0; i < POSE_PARAMS; i++)
        {
            int paramIndex = i;
            float sliderMin = -45f, sliderMax = 100f;
            if (paramIndex == 3 || paramIndex == 7 || paramIndex == 11 || paramIndex == 15 || paramIndex == 19) { sliderMin = -45f; sliderMax = 45f; }
            if (paramIndex == 19) { sliderMin = -100f; sliderMax = 100f; }   // thumb spread: VaM's param allows +/-100
            if (paramIndex == 20) { sliderMin = -90f; sliderMax = 90f; }
            JSONStorableFloat poseSlider = new JSONStorableFloat(PoseParamNames[i], _poseData[EditPose(pose)][i], sliderMin, sliderMax, true, true);
            poseSlider.setCallbackFunction += (float v) => {
                if (_poseUiUpdating) return;
                _poseData[EditPose(pose)][paramIndex] = v;
                SavePoseData();
            };
            UIDynamicSlider poseSliderUI = CreateSlider(poseSlider, false);
            poseSliderUI.valueFormat = "F0";
            _poseSliders[pose][i] = poseSlider;
        }

        UIDynamicButton logPoseButton = CreateButton("Log Pose Values", false);
        logPoseButton.button.onClick.AddListener(() => LogPose(EditPose(pose)));
        UIDynamicButton resetPoseButton = CreateButton("Reset Pose To Defaults", false);
        resetPoseButton.button.onClick.AddListener(() => ResetPoseToDefaults(EditPose(pose)));

        CreateSpacer(false).height = 20f;

        _testHandChoosers[pose] = new JSONStorableStringChooser("Finger Test Hold", new List<string> { "Off", "Right", "Left", "Both" }, "Off", "Finger Test Hold (forces this pose)");
        CreatePopup(_testHandChoosers[pose], false);
        _testFingerJSONs[pose] = new JSONStorableFloat("Test Fingers", 1f, 0f, 1f, true, true);
        CreateSlider(_testFingerJSONs[pose], false).valueFormat = "F2";
        _testThumbBendJSONs[pose] = new JSONStorableFloat("Test Thumb Bend", 1f, 0f, 1f, true, true);
        CreateSlider(_testThumbBendJSONs[pose], false).valueFormat = "F2";
        _testThumbInOutJSONs[pose] = new JSONStorableFloat("Test Thumb In/Out", 1f, 0f, 4f, true, true);
        CreateSlider(_testThumbInOutJSONs[pose], false).valueFormat = "F2";
        _testThumbTwistJSONs[pose] = new JSONStorableFloat("Test Thumb Twist", 1f, 0f, 1f, true, true);
        CreateSlider(_testThumbTwistJSONs[pose], false).valueFormat = "F2";

        CreateSpacer(false).height = 20f;
    }

    protected string TestHoldSummary()
    {
        StringBuilder sb = new StringBuilder();
        for (int ps = 0; ps < POSE_COUNT; ps++)
        {
            string v = _testHandChoosers[ps] == null ? "n/a" : _testHandChoosers[ps].val;
            if (sb.Length > 0) sb.Append(", ");
            sb.Append(PoseNames[ps]).Append("=").Append(v);
        }
        return sb.ToString();
    }

    // Take the hand's fingers over: switch its finger control mode to JSONParams so the finger values drive the joints
    protected void EngageFingers(FingerHand h)
    {
        if (h == null || !h.valid || h.engaged) return;
        // never remember JSONParams as the "original" (a stale mode left by an earlier session would pin the hand there for good)
        h.originalMode = h.modeParam.val == "JSONParams" ? "Morphs" : h.modeParam.val;
        for (int i = 0; i < 15; i++) h.oBend[i] = h.bend[i].val;
        for (int i = 0; i < 5; i++) h.oSpread[i] = h.spread[i].val;
        Array.Clear(h.cBend, 0, 15); Array.Clear(h.cSpread, 0, 5); Array.Clear(h.cTwist, 0, 5);
        Array.Clear(h.tBend, 0, 15); Array.Clear(h.tSpread, 0, 5); Array.Clear(h.tTwist, 0, 5);
        if (h.modeParam.val != "JSONParams") h.modeParam.val = "JSONParams";
        h.engaged = true;
        h.forceWrite = true;
    }

    // Give the fingers back: restore the original finger control mode and the values that were there before
    protected void DisengageFingers(FingerHand h)
    {
        if (h == null || !h.valid) return;
        h.targetSet = false;
        if (!h.engaged)
        {
            // not ours, but a hand stuck in JSONParams hides the finger morphs (vagina fingering), so pull it back to Morphs
            try { if (running_plugin && h.modeParam.val == "JSONParams") h.modeParam.val = "Morphs"; } catch (Exception) { }
            return;
        }
        h.engaged = false;
        try
        {
            if (h.modeParam.val != h.originalMode) h.modeParam.val = h.originalMode;
            for (int i = 0; i < 15; i++) h.bend[i].val = h.oBend[i];
            for (int i = 0; i < 5; i++) h.spread[i].val = h.oSpread[i];
        }
        catch (Exception e)
        {
            // the atom may have been removed already
            SuperController.LogError($"{nameof(DiviningLipsAndHands)}.{nameof(DisengageFingers)}: {e}");
        }
        Array.Clear(h.cBend, 0, 15); Array.Clear(h.cSpread, 0, 5); Array.Clear(h.cTwist, 0, 5);
        Array.Clear(h.tBend, 0, 15); Array.Clear(h.tSpread, 0, 5); Array.Clear(h.tTwist, 0, 5);
    }

    protected void ReleaseAllFingerBones()
    {
        foreach (PersonInfo p in ListOfPersonAtoms)
        {
            DisengageFingers(p.fingersR);
            DisengageFingers(p.fingersL);
            // the debug markers belong to the old finger objects, which are about to be dropped
            DestroyHandPreview(p.fingersR);
            DestroyHandPreview(p.fingersL);
        }
    }

    // Set where the fingers should go this frame. fingerFrac closes the four fingers (0..1 of the pose angles),
    // thumbBendFrac closes the thumb segments and thumbInOutFrac applies the thumb spread / twist.
    protected void SetFingerTargets(FingerHand h, int pose, float fingerFrac, float thumbBendFrac, float thumbInOutFrac, float thumbTwistFrac = -1f)
    {
        if (h == null || !h.valid) return;
        if (thumbTwistFrac < 0f) thumbTwistFrac = thumbInOutFrac;   // default: twist follows the in/out amount
        thumbTwistFrac = Mathf.Max(0f, thumbTwistFrac);
        float[] P = _poseData[pose];
        fingerFrac = Mathf.Max(0f, fingerFrac);
        thumbBendFrac = Mathf.Max(0f, thumbBendFrac);
        thumbInOutFrac = Mathf.Max(0f, thumbInOutFrac);
        for (int f = 1; f <= 4; f++)
        {
            int b = (f - 1) * 4;
            h.tBend[f * 3] = P[b] * fingerFrac;
            h.tBend[f * 3 + 1] = P[b + 1] * fingerFrac;
            h.tBend[f * 3 + 2] = P[b + 2] * fingerFrac;
            h.tSpread[f] = P[b + 3] * fingerFrac;
            h.tTwist[f] = 0f;
        }
        h.tBend[0] = P[16] * thumbBendFrac;
        h.tBend[1] = P[17] * thumbBendFrac;
        h.tBend[2] = P[18] * thumbBendFrac;
        h.tSpread[0] = P[19] * thumbInOutFrac;
        h.tTwist[0] = P[20] * thumbTwistFrac;
        h.lastPose = pose;
        h.lastFingerFrac = fingerFrac;
        h.lastThumbBendFrac = thumbBendFrac;
        h.lastThumbInOutFrac = thumbInOutFrac;
        h.lastThumbOpen = 0f;
        h.targetSet = true;
    }

    // Vagina fingering: the chosen pose closes with the hand distance (capped by Fingering Hand Amount) and the
    // fingering animation curls the fingers a little further and back (Animation Fingering Vagina Amount / speed).
    protected void SetVaginaFingerTargets(FingerHand h, int pose, float handAmount, float thumbAmount)
    {
        float baseAmt = Mathf.Clamp(handAmount, 0f, _vag_fingers_amountJSON.val);
        float thumbFrac = Mathf.Clamp01(thumbAmount);
        float anim = Mathf.Clamp(fingers_lerpValue * thumbFrac, 0f, Fingering_minmaxJSON.val);
        // the thumb closes together with the fingers (it used to follow the tighter fingering range, which left it
        // straight / out of the way until the hand was almost there); only the animation uses the fingering range
        SetFingerTargets(h, pose, baseAmt, baseAmt, baseAmt);
        // only the two fingers that do the fingering wiggle: index + middle, or middle + ring
        float wiggle = baseAmt * (1f + anim);
        float[] P = _poseData[pose];
        int first = pose == POSE_VAG_HORIZONTAL ? 2 : 1;   // finger ids: 1 index, 2 middle, 3 ring, 4 pinky
        for (int f = first; f <= first + 1; f++)
        {
            int b = (f - 1) * 4;
            h.tBend[f * 3] = P[b] * wiggle;
            h.tBend[f * 3 + 1] = P[b + 1] * wiggle;
            h.tBend[f * 3 + 2] = P[b + 2] * wiggle;
            h.tSpread[f] = P[b + 3] * wiggle;
        }
    }

    // Penis grab only, call after SetFingerTargets: open the thumb out of the way while the hand comes in, so it
    // ends up on the far side of the shaft and wraps around it instead of landing on top. Same curve as the old
    // morph version: the thumb is fully open at the Thumb Bend Range distance, opens gradually on the way in
    // (x1.5) and snaps shut quickly once the hand is closer than that (x4).
    protected void AddThumbOpen(FingerHand h, float distance)
    {
        if (h == null || !h.valid) return;
        float range = _thumbBendRangeJSON.val;
        float change = Mathf.Max(_morpheChangeRangeJSON.val, 0.0001f);
        float offset = distance - range;
        float absDistance = Mathf.Abs(offset) * (offset < 0f ? 4.0f : 1.5f);
        float open = 1f - (absDistance - (range - change)) / (2f * change);   // > 0 while the thumb should be open
        float bendOpen = Mathf.Clamp(open, 0f, _thumb_Bend_amountJSON.val);   // was the Thumb Bend / Thumb Grasp morphs
        float outOpen = Mathf.Clamp01(open);                                  // was the Thumb In-Out morph
        for (int s = 0; s < 3; s++) h.tBend[s] -= bendOpen * _thumbOpenBendJSON.val;
        h.tSpread[0] += outOpen * _thumbOpenSpreadJSON.val;
        h.lastThumbOpen = outOpen;
    }

    // 0 at the range distance, rising to 1 once the hand is 2x the morph change range closer (the old morph ramp)
    protected float GraspAmount(float distance, float range)
    {
        float change = Mathf.Max(_morpheChangeRangeJSON.val, 0.0001f);
        return -(distance - (range - change)) / (2f * change);
    }

    // Set the finger targets for a hand that is within the target distance of something it grabs.
    // Penis / testes / nipple wrap the fingers (+ thumb) with their own range and pose, vagina picks the fingering pose.
    protected void ApplyGraspTargets(FingerHand h, string targetType, float distance)
    {
        switch (targetType)
        {
            case "penis":
            {
                // the fingers wrap with the grip amount (Hand Grasp Range), the thumb closes with its own range (Thumb Grasp Range)
                float thumb = DoMorphValue(GraspAmount(distance, _thumbGraspRangeJSON.val), 1f);
                SetFingerTargets(h, POSE_PENIS, DoMorphValue(GraspAmount(distance, _handGraspRangeJSON.val), _hand_grasp_amountJSON.val), thumb, thumb);
                AddThumbOpen(h, distance);
                break;
            }
            case "testes":
            {
                float thumb = DoMorphValue(GraspAmount(distance, _testesThumbGraspRangeJSON.val), 1f);
                SetFingerTargets(h, POSE_TESTES, DoMorphValue(GraspAmount(distance, _testesGraspRangeJSON.val), _testesGraspAmountJSON.val), thumb, thumb);
                break;
            }
            case "nipple":
            {
                float grip = DoMorphValue(GraspAmount(distance, _handGraspRangeJSON.val), _hand_tit_grasp_amountJSON.val);
                SetFingerTargets(h, POSE_TIT, grip, grip, grip);
                break;
            }
            case "vagina_vertical":
            case "vagina_horizontal":
                SetVaginaFingerTargets(h, targetType == "vagina_vertical" ? POSE_VAG_VERTICAL : POSE_VAG_HORIZONTAL,
                    GraspAmount(distance, _vagHandRangeJSON.val), GraspAmount(distance, _vagFingeringRangeJSON.val));
                break;
        }
    }

    // Idle fingers: the Idle pose angles are the resting angles (amount 1.0). They wander +/- by the idle move amount,
    // curl a bit more (idle bend amount) while the hand is still and relax by half while it is moving.
    protected void SetIdleFingerTargets(FingerHand h, float idleLerp, float moveSpeed)
    {
        float moveAmt = _idle_fingers_move_amountJSON.val;
        // idleLerp wanders between moveAmt / 2 and moveAmt: map that to -1 .. 1
        float wander = moveAmt > 0.0001f ? Mathf.Clamp((idleLerp / moveAmt - 0.75f) / 0.25f, -1f, 1f) : 0f;
        float still = Mathf.Clamp01((0.01f - moveSpeed) / 0.01f);
        float moving = Mathf.Clamp01(moveSpeed / 0.01f);
        float relax = 1f - 0.5f * moving;
        float bendExtra = still * _idle_fingers_bend_amountJSON.val;
        float fingers = Mathf.Max(0f, 1f + wander * moveAmt + bendExtra) * relax;
        float thumb = Mathf.Max(0f, 1f + wander * moveAmt * _idleThumbVariationJSON.val + bendExtra) * relax;
        SetFingerTargets(h, POSE_IDLE, fingers, thumb, thumb);
    }

    protected static float StepFinger(float current, float target, float closeStep, float releaseStep)
    {
        // moving away from the neutral pose closes at the close speed, moving back towards it releases at the return speed
        return Mathf.MoveTowards(current, target, Mathf.Abs(target) > Mathf.Abs(current) ? closeStep : releaseStep);
    }

    protected static void WriteFingerValue(JSONStorableFloat param, float value, ref float written, bool force)
    {
        // rewrite when the target moved, or when something else changed the param since we last wrote it
        // (written holds the value the param actually kept, so a clamped value does not trigger a rewrite every frame)
        if (force || Mathf.Abs(value - written) > 0.01f || Mathf.Abs(param.val - written) > 0.01f)
        {
            param.val = value;
            written = param.val;
        }
    }

    // Once per frame per hand: ease towards the targets that were set this frame and write them to the finger joints.
    // No target set = release: ease back to neutral and then hand the fingers back to VaM.
    protected void UpdateFingerHand(FingerHand h)
    {
        if (h == null || !h.valid) return;
        bool hadTarget = h.targetSet;
        h.targetSet = false;
        if (!hadTarget && !h.engaged) return;

        if (hadTarget)
        {
            EngageFingers(h);
        }
        else
        {
            Array.Clear(h.tBend, 0, 15); Array.Clear(h.tSpread, 0, 5); Array.Clear(h.tTwist, 0, 5);
        }

        float closeStep = Mathf.Max(0.1f, _fingerCloseSpeedJSON.val);
        float releaseStep = Mathf.Max(0.05f, _return_to_zero_speedJSON.val * 100f);
        float maxAbs = 0f;
        for (int i = 0; i < 15; i++)
        {
            h.cBend[i] = StepFinger(h.cBend[i], h.tBend[i], closeStep, releaseStep);
            maxAbs = Mathf.Max(maxAbs, Mathf.Abs(h.cBend[i]));
        }
        for (int i = 0; i < 5; i++)
        {
            h.cSpread[i] = StepFinger(h.cSpread[i], h.tSpread[i], closeStep, releaseStep);
            h.cTwist[i] = StepFinger(h.cTwist[i], h.tTwist[i], closeStep, releaseStep);
            maxAbs = Mathf.Max(maxAbs, Mathf.Max(Mathf.Abs(h.cSpread[i]), Mathf.Abs(h.cTwist[i])));
        }

        if (h.control.possessed && h.allowPossessParam.val)
        {
            // the VR / desktop controllers are driving the fingers: do not fight them, rewrite everything once they let go
            h.forceWrite = true;
        }
        else
        {
            bool force = h.forceWrite;
            h.forceWrite = false;
            for (int i = 0; i < 15; i++) WriteFingerValue(h.bend[i], h.cBend[i], ref h.wBend[i], force);
            for (int i = 0; i < 5; i++) WriteFingerValue(h.spread[i], h.cSpread[i], ref h.wSpread[i], force);
        }

        if (!hadTarget && maxAbs < 0.05f) DisengageFingers(h);
    }

    // Called at the end of the hand logic for each person
    protected void UpdateFingerBones(ref PersonInfo p)
    {
        if (p.fingersR == null && p.fingersL == null) return;
        for (int ps = 0; ps < POSE_COUNT; ps++)
        {
            if (_testHandChoosers[ps] == null) continue;
            string test = _testHandChoosers[ps].val;
            if (test == "Right" || test == "Both")
            {
                SetFingerTargets(p.fingersR, EditPose(ps), _testFingerJSONs[ps].val, _testThumbBendJSONs[ps].val, _testThumbInOutJSONs[ps].val, _testThumbTwistJSONs[ps].val);
            }
            if (test == "Left" || test == "Both")
            {
                SetFingerTargets(p.fingersL, EditPose(ps), _testFingerJSONs[ps].val, _testThumbBendJSONs[ps].val, _testThumbInOutJSONs[ps].val, _testThumbTwistJSONs[ps].val);
            }
        }
        UpdateFingerHand(p.fingersR);
        UpdateFingerHand(p.fingersL);
        ApplyThumbRoll(p.fingersR);
        ApplyThumbRoll(p.fingersL);
    }

    // Roll the thumb about its own length: add the eased twist angle onto the first thumb joint's target rotation.
    // VaM may rewrite targetRotation at any time, so the value we wrote is remembered: if it is still there it is
    // replaced from the remembered base (no build-up), if VaM changed it the new value becomes the base.
    protected void ApplyThumbRoll(FingerHand h)
    {
        if (h == null || !h.valid || h.thumbJoint == null) return;
        bool driving = h.engaged && !(h.control.possessed && h.allowPossessParam.val);
        float angle = driving ? h.cTwist[0] : 0f;
        Quaternion cur = h.thumbJoint.targetRotation;
        bool ours = h.twistHasWritten && Quaternion.Angle(cur, h.twistWritten) < 0.001f;
        Quaternion baseRot = ours ? h.twistBase : cur;
        if (Mathf.Abs(angle) < 0.01f)
        {
            if (ours) h.thumbJoint.targetRotation = baseRot;   // hand the joint back untouched
            h.twistHasWritten = false;
            return;
        }
        // the joint's Z axis is the one that rolls the thumb about its length (found by trying X / Y / Z in the game)
        h.thumbJoint.targetRotation = baseRot * Quaternion.AngleAxis(angle, Vector3.forward);
        h.twistBase = baseRot;
        h.twistWritten = h.thumbJoint.targetRotation;
        h.twistHasWritten = true;
    }

    ///////////////////////
    // FINGER POSE TUNING DATA
    ///////////////////////

    protected string SerializePoseData()
    {
        string[] poses = new string[POSE_COUNT];
        for (int p = 0; p < POSE_COUNT; p++)
        {
            string[] vals = new string[POSE_PARAMS];
            for (int i = 0; i < POSE_PARAMS; i++) vals[i] = _poseData[p][i].ToString("0.###", CultureInfo.InvariantCulture);
            poses[p] = string.Join(",", vals);
        }
        return string.Join("|", poses);
    }

    protected void ParsePoseData(string data)
    {
        if (string.IsNullOrEmpty(data)) return;
        string[] poses = data.Split('|');
        for (int p = 0; p < POSE_COUNT && p < poses.Length; p++)
        {
            string[] vals = poses[p].Split(',');
            if (vals.Length != POSE_PARAMS) continue;
            for (int i = 0; i < POSE_PARAMS; i++)
            {
                float v;
                if (float.TryParse(vals[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v)) _poseData[p][i] = v;
            }
        }
    }

    protected void SavePoseData()
    {
        if (_fingerPoseDataJSON == null) return;
        _poseDataSelfWrite = true;
        _fingerPoseDataJSON.val = SerializePoseData();
        _poseDataSelfWrite = false;
    }

    protected void OnPoseDataChanged(string data)
    {
        // a scene / preset load restored the pose data: take it over and refresh the sliders
        if (_poseDataSelfWrite) return;
        ParsePoseData(data);
        LoadPoseIntoSliders();
    }

    protected void LoadPoseIntoSliders()
    {
        _poseUiUpdating = true;
        try
        {
            for (int pose = 0; pose < POSE_COUNT; pose++)
            {
                if (_poseSliders[pose] == null) continue;
                for (int i = 0; i < POSE_PARAMS; i++)
                {
                    if (_poseSliders[pose][i] != null) _poseSliders[pose][i].val = _poseData[EditPose(pose)][i];
                }
            }
        }
        finally
        {
            _poseUiUpdating = false;
        }
    }

    protected void ResetPoseToDefaults(int pose)
    {
        float[][] defaults = BuildDefaultPoseData();
        Array.Copy(defaults[pose], _poseData[pose], POSE_PARAMS);
        SavePoseData();
        LoadPoseIntoSliders();
    }

    // Readable text for one pose (also used by the debug readout)
    protected string FormatPose(int pose)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        float[] P = _poseData[pose];
        StringBuilder sb = new StringBuilder();
        sb.Append("[").Append(PoseNames[pose]).Append("] degrees at 100%\n");
        string[] fingerNames = new string[] { "Index ", "Middle", "Ring  ", "Pinky " };
        for (int f = 0; f < 4; f++)
        {
            int b = f * 4;
            sb.Append("  ").Append(fingerNames[f])
                .Append(": prox ").Append(P[b].ToString("0.#", ci))
                .Append("  mid ").Append(P[b + 1].ToString("0.#", ci))
                .Append("  dist ").Append(P[b + 2].ToString("0.#", ci))
                .Append("  spread ").Append(P[b + 3].ToString("0.#", ci)).Append("\n");
        }
        sb.Append("  Thumb : prox ").Append(P[16].ToString("0.#", ci))
            .Append("  mid ").Append(P[17].ToString("0.#", ci))
            .Append("  dist ").Append(P[18].ToString("0.#", ci))
            .Append("  spread(in/out) ").Append(P[19].ToString("0.#", ci))
            .Append("  twist(in/out) ").Append(P[20].ToString("0.#", ci)).Append("\n");
        string[] vals = new string[POSE_PARAMS];
        for (int i = 0; i < POSE_PARAMS; i++) vals[i] = P[i].ToString("0.###", ci);
        sb.Append("  Raw: ").Append(string.Join(",", vals)).Append("\n");
        return sb.ToString();
    }

    // Prints the values of the pose being edited so they can be copied out of the VaM message log
    protected void LogPose(int pose)
    {
        SuperController.LogMessage("DiviningLipsAndHands finger pose " + FormatPose(pose));
    }

    ///////////////////////
    // TABS
    ///////////////////////

    // A full width spacer holding a horizontal row of equal width buttons (the way VamTimeline's ScreenTabs does it).
    // The buttons are children of the spacer, so only the spacer is in leftUIElements. Returns the spacer.
    // Buttons start..start+count-1 go into this row, on the given side. A full width row is two of these (left + right column).
    protected UIDynamic CreateButtonRow(bool rightSide, float height, string[] labels, Color[] colors, int fontSize, UIDynamicButton[] buttons, int start, int count, UnityAction<int> onSelect)
    {
        UIDynamic row = CreateSpacer(rightSide);
        row.height = height;
        HorizontalLayoutGroup group = row.gameObject.AddComponent<HorizontalLayoutGroup>();
        group.spacing = 4f;
        group.childForceExpandWidth = true;
        group.childControlWidth = true;
        group.childControlHeight = false;
        for (int i = start; i < start + count; i++)
        {
            int index = i;
            UIDynamicButton btn = Instantiate(manager.configurableButtonPrefab).GetComponent<UIDynamicButton>();
            btn.transform.SetParent(group.transform, false);
            btn.label = labels[i];
            btn.buttonColor = colors[i];
            btn.buttonText.fontSize = fontSize;
            // the prefab has a minimum width that makes a 5 button row wider than the column, let the layout shrink it
            LayoutElement le = btn.GetComponent<LayoutElement>();
            if (le == null) le = btn.gameObject.AddComponent<LayoutElement>();
            le.minWidth = 0f;
            le.preferredWidth = 0f;
            le.flexibleWidth = 1f;
            btn.button.onClick.AddListener(() => onSelect(index));
            buttons[i] = btn;
        }
        return row;
    }

    // Every UI element created since the last call is assigned to the given tab.
    // MVRScript keeps the elements it creates in leftUIElements / rightUIElements, in creation order.
    protected void TagNewUI(int tab)
    {
        for (int i = _uiTaggedLeft; i < leftUIElements.Count; i++) _tabElements[tab].Add(leftUIElements[i]);
        for (int i = _uiTaggedRight; i < rightUIElements.Count; i++) _tabElements[tab].Add(rightUIElements[i]);
        SkipTaggedUI();
    }

    // Elements created before this call stay visible on every tab (the tab buttons themselves, the session plugin toggle)
    protected void SkipTaggedUI()
    {
        _uiTaggedLeft = leftUIElements.Count;
        _uiTaggedRight = rightUIElements.Count;
    }

    // Sub tabs (Hands tab only): every UI element created since the last call belongs to the given sub tab.
    // Elements that are never marked count as General.
    protected void MarkSub(int sub)
    {
        for (int i = _subTaggedLeft; i < leftUIElements.Count; i++) _subOf[leftUIElements[i]] = sub;
        for (int i = _subTaggedRight; i < rightUIElements.Count; i++) _subOf[rightUIElements[i]] = sub;
        SkipSub();
    }

    protected void SkipSub()
    {
        _subTaggedLeft = leftUIElements.Count;
        _subTaggedRight = rightUIElements.Count;
    }

    protected void SetSub(int sub)
    {
        _activeSub = sub;
        SetTab(_activeTab);
    }

    protected void SetTab(int tab)
    {
        _activeTab = tab;
        for (int t = 0; t < TAB_COUNT; t++)
        {
            foreach (Transform element in _tabElements[t])
            {
                if (element == null) continue;
                bool show = t == tab;
                if (show && t == TAB_HANDS)
                {
                    // on the Hands tab only the picked sub tab shows
                    int sub;
                    if (!_subOf.TryGetValue(element, out sub)) sub = SUB_GENERAL;
                    show = sub == _activeSub;
                }
                element.gameObject.SetActive(show);
            }
            if (_tabButtons[t] != null) _tabButtons[t].buttonColor = (t == tab) ? SelectedTabColor : TabColors[t];
        }
        // the sub tab row only exists on the Hands tab
        if (_subRowLeft != null) _subRowLeft.gameObject.SetActive(tab == TAB_HANDS);
        if (_subRowRight != null) _subRowRight.gameObject.SetActive(tab == TAB_HANDS);
        for (int s = 0; s < SUB_COUNT; s++)
        {
            if (_subButtons[s] != null) _subButtons[s].buttonColor = (s == _activeSub) ? SelectedTabColor : SubColors[s];
        }
        if (tab == TAB_DEBUG) RefreshDebugReadout();
    }

    ///////////////////////
    // DEBUG READOUT
    ///////////////////////

    protected static void AppendSetting(StringBuilder sb, string label, JSONStorableFloat setting)
    {
        if (setting == null) return;
        sb.Append("  ").Append(label).Append(" = ").Append(setting.val.ToString("0.###", CultureInfo.InvariantCulture)).Append("\n");
    }

    protected static void AppendFingerValues(StringBuilder sb, string label, float[] bend, float[] spread, float[] twist)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        sb.Append("      ").Append(label).Append(": ");
        for (int f = 0; f < 5; f++)
        {
            sb.Append(FingerIds[f]).Append(" ")
                .Append(bend[f * 3].ToString("0", ci)).Append("/")
                .Append(bend[f * 3 + 1].ToString("0", ci)).Append("/")
                .Append(bend[f * 3 + 2].ToString("0", ci))
                .Append(" s").Append(spread[f].ToString("0", ci));
            if (f == 0) sb.Append(" t").Append(twist[f].ToString("0", ci));
            sb.Append(f < 4 ? " | " : "");
        }
        sb.Append("\n");
    }

    protected string BuildDebugReadout()
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        StringBuilder sb = new StringBuilder();
        sb.Append("DiviningLipsAndHands debug readout\n");
        sb.Append("running=").Append(running_plugin)
            .Append("  handGrasp=").Append(_handGraspEnabledJSON.val)
            .Append("  idle=").Append(_handIdleEnabledJSON.val)
            .Append("  disableFingerControlOnPossess=").Append(_disableFingerControlPossessJSON.val)
            .Append("  testHold: ").Append(TestHoldSummary()).Append("\n\n");

        sb.Append("== FINGER POSES ==\n");
        for (int p = 0; p < POSE_COUNT; p++) sb.Append(FormatPose(p));

        sb.Append("\n== HAND SETTINGS ==\n");
        AppendSetting(sb, "Hand Grasp Range", _handGraspRangeJSON);
        AppendSetting(sb, "Thumb Grasp Range", _thumbGraspRangeJSON);
        AppendSetting(sb, "Thumb Bend Range", _thumbBendRangeJSON);
        AppendSetting(sb, "Hand Grasp Amount", _hand_grasp_amountJSON);
        AppendSetting(sb, "Hand Tit Grasp Amount", _hand_tit_grasp_amountJSON);
        AppendSetting(sb, "Testes Hand Grasp Range", _testesGraspRangeJSON);
        AppendSetting(sb, "Testes Thumb Grasp Range", _testesThumbGraspRangeJSON);
        AppendSetting(sb, "Testes Hand Grasp Amount", _testesGraspAmountJSON);
        AppendSetting(sb, "Thumb Bend Amount", _thumb_Bend_amountJSON);
        AppendSetting(sb, "Thumb Open Bend", _thumbOpenBendJSON);
        AppendSetting(sb, "Thumb Open Spread", _thumbOpenSpreadJSON);
        AppendSetting(sb, "Finger close speed [deg/frame]", _fingerCloseSpeedJSON);
        AppendSetting(sb, "Return to zero speed", _return_to_zero_speedJSON);
        AppendSetting(sb, "Idle finger speed", _idle_fingers_speedJSON);
        AppendSetting(sb, "Idle finger bend amount", _idle_fingers_bend_amountJSON);
        AppendSetting(sb, "Idle finger move amount", _idle_fingers_move_amountJSON);
        AppendSetting(sb, "Idle thumb move amount (x finger move)", _idleThumbVariationJSON);
        AppendSetting(sb, "Vagina Hand Range", _vagHandRangeJSON);
        AppendSetting(sb, "Vagina Fingering Range", _vagFingeringRangeJSON);
        AppendSetting(sb, "Fingering Hand Amount", _vag_fingers_amountJSON);
        AppendSetting(sb, "Animation Fingering Vagina Amount", Fingering_minmaxJSON);
        AppendSetting(sb, "Fingering animation speed", _vag_fingers_speedJSON);
        AppendSetting(sb, "Pussy Hands React Radius Amount", _cylinderRadiusAmountJSON);
        AppendSetting(sb, "Pussy Hands React Height Amount", _cylinderHeightAmountJSON);
        sb.Append("  Vagina pose being edited = ").Append(_vagFingeringChooser == null ? "n/a" : _vagFingeringChooser.val).Append("  swap poses = ").Append(_vagSwapPosesJSON.val).Append("\n");
        AppendSetting(sb, "Morphe Range of Change", _morpheChangeRangeJSON);
        AppendSetting(sb, "Min Target Distance [cm]", _minTargetDistanceJSON);
        AppendSetting(sb, "Hand Targeting Offset X", _handOffsetXJSON);
        AppendSetting(sb, "Hand Targeting Offset Y", _handOffsetYJSON);
        AppendSetting(sb, "Hand Targeting Offset Z", _handOffsetZJSON);

        sb.Append("\n== LIVE (finger angles are prox/mid/dist, s = spread, t = twist) ==\n");
        int count = 0;
        foreach (PersonInfo p in ListOfPersonAtoms)
        {
            if (p.PersonAtom == null || p.PersonAtom.type != "Person") continue;
            count++;
            sb.Append("Person ").Append(p.PersonAtom.uid).Append(p.PersonAtom.on ? "" : " (atom off)").Append("\n");
            // old finger morphs that are still set would show a hand shape on top of the finger bones
            try
            {
                DAZCharacterSelector dbgDcs = p.PersonAtom.GetStorableByID("geometry") as DAZCharacterSelector;
                string stuck = "";
                if (dbgDcs != null && dbgDcs.morphsControlUI != null)
                {
                    foreach (string mn in RetiredHandMorphs)
                    {
                        DAZMorph dm = dbgDcs.morphsControlUI.GetMorphByDisplayName(mn);
                        if (dm != null && Mathf.Abs(dm.morphValue) > 0.0001f) stuck += (stuck.Length > 0 ? ", " : "") + mn + "=" + dm.morphValue.ToString("0.###", ci);
                    }
                }
                sb.Append("  Old hand morphs still set: ").Append(stuck.Length > 0 ? stuck : "none").Append("\n");
            }
            catch (Exception) { }
            for (int side = 0; side < 2; side++)
            {
                FingerHand h = side == 0 ? p.fingersR : p.fingersL;
                sb.Append("  ").Append(side == 0 ? "Right hand" : "Left hand").Append(": ");
                if (h == null || !h.valid)
                {
                    sb.Append("finger controls not found\n");
                    continue;
                }
                sb.Append("target=").Append(h.lastTarget)
                    .Append(" dist=").Append(h.lastDistance.ToString("0.000", ci))
                    .Append(" engaged=").Append(h.engaged)
                    .Append(" mode=").Append(h.modeParam.val)
                    .Append(" possessed=").Append(h.control.possessed)
                    .Append(" allowPossessFingers=").Append(h.allowPossessParam.val).Append("\n");
                sb.Append("      last pose=").Append(h.lastPose >= 0 ? PoseNames[h.lastPose] : "none")
                    .Append(" fingerAmt=").Append(h.lastFingerFrac.ToString("0.00", ci))
                    .Append(" thumbBendAmt=").Append(h.lastThumbBendFrac.ToString("0.00", ci))
                    .Append(" thumbInOutAmt=").Append(h.lastThumbInOutFrac.ToString("0.00", ci))
                    .Append(" thumbOpen=").Append(h.lastThumbOpen.ToString("0.00", ci)).Append("\n");
                if (h.engaged)
                {
                    AppendFingerValues(sb, "current", h.cBend, h.cSpread, h.cTwist);
                    AppendFingerValues(sb, "target ", h.tBend, h.tSpread, h.tTwist);
                    // what VaM's finger params hold right now: if this differs from "current", something else is writing them
                    float[] pb = new float[15], ps2 = new float[5];
                    for (int k = 0; k < 15; k++) pb[k] = h.bend[k].val;
                    for (int k = 0; k < 5; k++) ps2[k] = h.spread[k].val;
                    AppendFingerValues(sb, "VaM   ", pb, ps2, new float[5]);
                }
                // what VaM really holds for the thumb spread (shows clamping by the param's own range)
                sb.Append("      thumb spread param: val=").Append(h.spread[0].val.ToString("0.#", ci))
                    .Append(" range=").Append(h.spread[0].min.ToString("0.#", ci)).Append("..").Append(h.spread[0].max.ToString("0.#", ci)).Append("\n");
                // thumb joint dump: which axes are free / limited / locked, and the live local rotation
                for (int t = 1; t <= 3; t++)
                {
                    string rbName = (side == 0 ? "r" : "l") + "Thumb" + t;
                    Rigidbody trb = null;
                    foreach (Rigidbody rb in p.PersonAtom.rigidbodies) { if (rb != null && rb.name == rbName) { trb = rb; break; } }
                    ConfigurableJoint cj = trb == null ? null : trb.GetComponent<ConfigurableJoint>();
                    if (cj == null) { sb.Append("      ").Append(rbName).Append(": no joint\n"); continue; }
                    Vector3 le = trb.transform.localEulerAngles;
                    sb.Append("      ").Append(rbName)
                        .Append(" X=").Append(cj.angularXMotion).Append("[").Append(cj.lowAngularXLimit.limit.ToString("0", ci)).Append("..").Append(cj.highAngularXLimit.limit.ToString("0", ci)).Append("]")
                        .Append(" Y=").Append(cj.angularYMotion).Append("[").Append(cj.angularYLimit.limit.ToString("0", ci)).Append("]")
                        .Append(" Z=").Append(cj.angularZMotion).Append("[").Append(cj.angularZLimit.limit.ToString("0", ci)).Append("]")
                        .Append(" drive=").Append(cj.rotationDriveMode).Append(" slerpSpring=").Append(cj.slerpDrive.positionSpring.ToString("0", ci))
                        .Append(" localEuler=(").Append(le.x.ToString("0", ci)).Append(",").Append(le.y.ToString("0", ci)).Append(",").Append(le.z.ToString("0", ci)).Append(")\n");
                }
            }
        }
        if (count == 0) sb.Append("  no Person atoms found\n");
        return sb.ToString();
    }

    protected void RefreshDebugReadout()
    {
        if (_debugTextJSON == null) return;
        try
        {
            _debugTextJSON.val = BuildDebugReadout();
        }
        catch (Exception e)
        {
            _debugTextJSON.val = "debug readout failed: " + e;
        }
    }

    ///////////////////////
    // HAND TARGET MARKERS
    // Translucent always-on-top markers (same approach as PoleInTheHole): a white sphere where the hand measures its
    // distance from, a coloured sphere on the target it has chosen, and a line between the two.
    ///////////////////////

    // closest point on the (infinite) line a-b, the point DistanceNearsetBetweenLine measures to
    protected static Vector3 NearestPointOnLine(Vector3 point, Vector3 a, Vector3 b)
    {
        Vector3 dir = b - a;
        if (dir.sqrMagnitude < 0.00000001f) return a;
        dir.Normalize();
        return a + dir * Vector3.Dot(point - a, dir);
    }

    protected static Color HandTargetColor(string type)
    {
        if (type == "penis") return new Color(1f, 0.25f, 0.25f, 0.9f);
        if (type == "testes") return new Color(1f, 0.6f, 0.15f, 0.9f);
        if (type == "nipple") return new Color(1f, 0.5f, 0.8f, 0.9f);
        if (type != null && type.StartsWith("vagina")) return new Color(0.75f, 0.3f, 1f, 0.9f);
        if (type == "hip") return new Color(0.3f, 0.6f, 1f, 0.9f);
        return new Color(0.8f, 0.8f, 0.8f, 0.9f);
    }

    protected static Material CreatePreviewMaterial(Color color, int renderQueue)
    {
        // the always-on-top gizmo shader VaM ships with, as PoleInTheHole uses
        Shader shader = Shader.Find("Battlehub/RTGizmos/Handles");
        Material material = new Material(shader != null ? shader : Shader.Find("Sprites/Default"));
        material.color = color;
        if (shader != null)
        {
            material.SetFloat("_Offset", 1f);
            material.SetFloat("_MinAlpha", 1f);
        }
        material.renderQueue = renderQueue;
        return material;
    }

    protected GameObject CreatePreviewSphere(Color color, int renderQueue)
    {
        GameObject preview = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Collider previewCollider = preview.GetComponent<Collider>();
        if (previewCollider != null)
        {
            previewCollider.enabled = false;
            Destroy(previewCollider);
        }
        preview.GetComponent<Renderer>().material = CreatePreviewMaterial(color, renderQueue);
        return preview;
    }

    protected LineRenderer CreatePreviewLine(Color color, int renderQueue)
    {
        GameObject lineObject = new GameObject("DiviningLipsAndHandsTargetLine");
        LineRenderer line = lineObject.AddComponent<LineRenderer>();
        line.material = CreatePreviewMaterial(color, renderQueue);
        line.useWorldSpace = true;
        line.startWidth = 0.004f;
        line.endWidth = 0.004f;
        line.positionCount = 2;
        return line;
    }

    // the markers' materials are created by hand, so they have to be destroyed with the objects or they leak
    protected static void DestroyPreviewObject(GameObject go)
    {
        if (go == null) return;
        Renderer r = go.GetComponent<Renderer>();
        if (r != null && r.sharedMaterial != null) Destroy(r.sharedMaterial);
        Destroy(go);
    }

    protected void DestroyHandPreview(FingerHand h)
    {
        if (h == null) return;
        if (h.handPreview != null) { DestroyPreviewObject(h.handPreview); h.handPreview = null; }
        if (h.targetPreview != null) { DestroyPreviewObject(h.targetPreview); h.targetPreview = null; }
        if (h.targetLine != null) { DestroyPreviewObject(h.targetLine.gameObject); h.targetLine = null; }
        h.previewType = "";
    }

    protected void DestroyAllHandPreviews()
    {
        foreach (PersonInfo p in ListOfPersonAtoms)
        {
            DestroyHandPreview(p.fingersR);
            DestroyHandPreview(p.fingersL);
        }
        _handPreviewsActive = false;
    }

    protected void UpdateHandPreview(FingerHand h, bool show)
    {
        if (h == null) return;
        if (!show || !h.valid || !h.hasPoints)
        {
            DestroyHandPreview(h);
            return;
        }

        if (h.handPreview == null) h.handPreview = CreatePreviewSphere(new Color(1f, 1f, 1f, 0.6f), 3001);
        h.handPreview.transform.position = h.lastHandPoint;
        h.handPreview.transform.localScale = Vector3.one * 0.025f;

        if (h.lastTarget == "none")
        {
            // nothing targeted: only the hand's measuring point is shown
            if (h.targetPreview != null) h.targetPreview.SetActive(false);
            if (h.targetLine != null) h.targetLine.gameObject.SetActive(false);
            return;
        }

        if (h.targetPreview == null) h.targetPreview = CreatePreviewSphere(HandTargetColor(h.lastTarget), 3002);
        if (h.targetLine == null) h.targetLine = CreatePreviewLine(HandTargetColor(h.lastTarget), 3002);
        h.targetPreview.SetActive(true);
        h.targetLine.gameObject.SetActive(true);
        if (h.previewType != h.lastTarget)
        {
            // recolour only when the target type changes
            Color color = HandTargetColor(h.lastTarget);
            h.targetPreview.GetComponent<Renderer>().material.color = color;
            h.targetLine.material.color = color;
            h.previewType = h.lastTarget;
        }
        h.targetPreview.transform.position = h.lastTargetPoint;
        h.targetPreview.transform.localScale = Vector3.one * 0.04f;
        h.targetLine.SetPosition(0, h.lastHandPoint);
        h.targetLine.SetPosition(1, h.lastTargetPoint);
    }

    protected void UpdateHandTargetPreviews()
    {
        bool showR = _showRHandTargetJSON != null && _showRHandTargetJSON.val && running_plugin;
        bool showL = _showLHandTargetJSON != null && _showLHandTargetJSON.val && running_plugin;
        // nothing to draw and nothing left to clean up
        if (!showR && !showL && !_handPreviewsActive) return;
        foreach (PersonInfo p in ListOfPersonAtoms)
        {
            bool personOn = p.PersonAtom != null && p.PersonAtom.on;
            UpdateHandPreview(p.fingersR, showR && personOn);
            UpdateHandPreview(p.fingersL, showL && personOn);
        }
        _handPreviewsActive = showR || showL;
    }

    void Update()
    {
        try
        {
            UpdateHandTargetPreviews();
        }
        catch (Exception e)
        {
            SuperController.LogError($"{nameof(DiviningLipsAndHands)}.{nameof(Update)}: {e}");
        }

        // each time the plugin window is opened, re-apply the tab so only the active tab's options show
        try
        {
            bool uiVisible = UITransform != null && UITransform.gameObject.activeInHierarchy;
            if (uiVisible && !_uiWasVisible) SetTab(_activeTab);
            _uiWasVisible = uiVisible;
        }
        catch (Exception) { }

        // live debug readout, only while the Debug tab is open and Live Update is on
        if (_activeTab != TAB_DEBUG || _debugLiveJSON == null || !_debugLiveJSON.val) return;
        if (Time.unscaledTime < _debugNextRefresh) return;
        _debugNextRefresh = Time.unscaledTime + 0.25f;
        RefreshDebugReadout();
    }

    // FixedUpdate is called with each physics simulation frame by Unity
    void FixedUpdate()
    {
        if(running_plugin)
        {
            try
            {
                DoTimerTicks();
                //foreach (PersonInfo personInfo in ListOfPersonAtoms)
                for (int i = 0; i < ListOfPersonAtoms.Count; i++)
                {
                    // PersonInfo is a large struct: copy it once per person instead of on every list access
                    PersonInfo cur = ListOfPersonAtoms[i];
                    // atom may have been removed since the last sync
                    if (cur.PersonAtom == null) continue;
                    if (cur.PersonAtom.type == "Person" && cur.PersonAtom.on)
                    {
                        potentialRHandTargetDistance = _minTargetDistanceJSON.val * 0.01f;
                        potentialLHandTargetDistance = _minTargetDistanceJSON.val * 0.01f;
                        potentialMouthTargetDistance = _minTargetDistanceJSON.val * 0.01f;
                        potentialChestTargetDistance = _minTargetDistanceJSON.val * 0.01f;
                        rHandTargetType = "none";
                        lHandTargetType = "none";
                        rHandTargetPoint = Vector3.zero; lHandTargetPoint = Vector3.zero;
                        ChestTargetType = "none";
                        MouthTargetType = "none";

                        move_speed_right=Vector3.Distance(cur.atomRHand.transform.TransformPoint(GetOffset("rHand")), cur.rHandPosOld);
                        move_speed_left=Vector3.Distance(cur.atomLHand.transform.TransformPoint(GetOffset("lHand")), cur.lHandPosOld);

                        foreach (PersonInfo potentialTarget in ListOfPersonAtoms)
                        {
                            if (potentialTarget.PersonAtom == null) continue;
                            /////////////////////////
                            // Whats closest to what
                            /////////////////////////
                            if ((potentialTarget.PersonAtom.type == "Person" || potentialTarget.PersonAtom.type == "Dildo") && potentialTarget.PersonAtom.on)
                            {
                                //Penis targets
                                if ((_PenisGraspAnyGenderEnabledJSON.val || !potentialTarget.IsFemale  || potentialTarget.PersonAtom.type == "Dildo") && potentialTarget.penisMidControl != null && potentialTarget.penisTipControl != null)
                                {
                                    potentialRHandTarget = potentialTarget.penisMidControl;
                                    potentialRHandTIPTarget = potentialTarget.penisTipControl;
                                    potentialLHandTarget = potentialTarget.penisMidControl;
                                    potentialLHandTIPTarget = potentialTarget.penisTipControl;
                                    potentialMouthTarget = potentialTarget.penisMidControl;
                                    potentialChestTarget = potentialTarget.penisMidControl;

                                    if (_handGraspEnabledJSON.val)
                                    {
                                        //RIGHT HAND & LEFT HAND
                                        _tmpPotentialDistance = DistanceNearsetBetweenLine(cur.atomRHand.transform.TransformPoint(GetOffset("rHand")), potentialRHandTarget.transform.position, potentialRHandTIPTarget.transform.position);
                                        _tmpPotentialDistance2 = DistanceNearsetBetweenLine(cur.atomLHand.transform.TransformPoint(GetOffset("lHand")), potentialLHandTarget.transform.position, potentialLHandTIPTarget.transform.position);
                                        if (_tmpPotentialDistance < potentialRHandTargetDistance && (potentialRHandTarget.transform.position - cur.atomRHand.transform.TransformPoint(GetOffset("rHand"))).magnitude < (_minTargetDistanceJSON.val * 0.01f))
                                        {
                                            tmp_object_offset=(potentialTarget.PersonAtom.type == "Dildo" ? DildoOffsetJSON.val : 0f);
                                            potentialRHandTargetDistance = _tmpPotentialDistance + tmp_object_offset;
                                            rHandTargetType = "penis";
                                            rHandTargetPoint = NearestPointOnLine(cur.atomRHand.transform.TransformPoint(GetOffset("rHand")), potentialRHandTarget.transform.position, potentialRHandTIPTarget.transform.position);
                                        }
                                        if (_tmpPotentialDistance2 < potentialLHandTargetDistance && (potentialLHandTarget.transform.position - cur.atomLHand.transform.TransformPoint(GetOffset("lHand"))).magnitude < (_minTargetDistanceJSON.val * 0.01f))
                                        {
                                            tmp_object_offset=(potentialTarget.PersonAtom.type == "Dildo" ? DildoOffsetJSON.val : 0f);
                                            potentialLHandTargetDistance = _tmpPotentialDistance2 + tmp_object_offset;
                                            lHandTargetType = "penis";
                                            lHandTargetPoint = NearestPointOnLine(cur.atomLHand.transform.TransformPoint(GetOffset("lHand")), potentialLHandTarget.transform.position, potentialLHandTIPTarget.transform.position);
                                        }
                                    }

                                    if (_lipsSuckEnabledJSON.val || _lips2ndAnimationEnabledJSON.val || _TonguePlayEnabledJSON.val)
                                    {
                                        //MOUTH
                                        _tmpPotentialDistance=(potentialMouthTarget.transform.position - cur.atomMouth.transform.TransformPoint(GetOffset("Mouth"))).magnitude;
                                        if (_tmpPotentialDistance < potentialMouthTargetDistance)
                                        {
                                            MouthTargetType="penis";
                                            tmp_object_offset=(potentialTarget.PersonAtom.type == "Dildo" ? DildoOffsetJSON.val : 0f);
                                            potentialMouthTargetDistance = _tmpPotentialDistance + tmp_object_offset;
                                        }
                                    }

                                    //Chest Tit Fuck
                                    if(cur.IsFemale && _titFuckEnabledJSON.val  && potentialTarget.PersonAtom != cur.PersonAtom)
                                    {
                                        _tmpPotentialDistance=(potentialChestTarget.transform.position - cur.ChestTarget.transform.TransformPoint(GetOffset("Chest"))).magnitude;
                                        _tmpPotentialDistance2=(cur.atomRHand.transform.TransformPoint(GetOffset("rHand")) - cur.rNippleControl.transform.position).magnitude;
                                        _tmpPotentialDistance3=(cur.atomLHand.transform.TransformPoint(GetOffset("lHand")) - cur.lNippleControl.transform.position).magnitude;
                                        _tmpPotentialDistance = Mathf.Max(_tmpPotentialDistance, Mathf.Max(_tmpPotentialDistance2, _tmpPotentialDistance3));
                                        if (_tmpPotentialDistance < potentialChestTargetDistance)
                                        {
                                            ChestTargetType="penis";
                                            tmp_object_offset=(potentialTarget.PersonAtom.type == "Dildo" ? DildoOffsetJSON.val : 0f);
                                            potentialChestTargetDistance = _tmpPotentialDistance + tmp_object_offset;
                                        }
                                    }

                                }


                                //Testes targets
                                if ((_PenisGraspAnyGenderEnabledJSON.val || !potentialTarget.IsFemale) && potentialTarget.testesControl)
                                {
                                    potentialRHandTarget = potentialTarget.testesControl;
                                    potentialLHandTarget = potentialTarget.testesControl;
                                    potentialMouthTarget = potentialTarget.testesControl;

                                    if (_handGraspEnabledJSON.val)
                                    {
                                        //RIGHT HAND & LEFT HAND
                                        _tmpPotentialDistance = (potentialRHandTarget.transform.TransformPoint(GetOffset("Testes")) -cur.atomRHand.transform.TransformPoint(GetOffset("rHand"))).magnitude;
                                        _tmpPotentialDistance2 = (potentialLHandTarget.transform.TransformPoint(GetOffset("Testes")) -cur.atomLHand.transform.TransformPoint(GetOffset("lHand"))).magnitude;
                                        if (_tmpPotentialDistance < potentialRHandTargetDistance && (potentialRHandTarget.transform.position - cur.atomRHand.transform.TransformPoint(GetOffset("rHand"))).magnitude < (_minTargetDistanceJSON.val * 0.01f))
                                        {
                                            potentialRHandTargetDistance = _tmpPotentialDistance;
                                            rHandTargetType = "testes";
                                            rHandTargetPoint = potentialRHandTarget.transform.TransformPoint(GetOffset("Testes"));
                                        }
                                        if (_tmpPotentialDistance2 < potentialLHandTargetDistance && (potentialLHandTarget.transform.position - cur.atomLHand.transform.TransformPoint(GetOffset("lHand"))).magnitude < (_minTargetDistanceJSON.val * 0.01f))
                                        {
                                            potentialLHandTargetDistance = _tmpPotentialDistance2;
                                            lHandTargetType = "testes";
                                            lHandTargetPoint = potentialLHandTarget.transform.TransformPoint(GetOffset("Testes"));
                                        }
                                    }

                                    if (_lipsSuckEnabledJSON.val || _lips2ndAnimationEnabledJSON.val || _TonguePlayEnabledJSON.val)
                                    {
                                        //MOUTH
                                        _tmpPotentialDistance=(potentialMouthTarget.transform.position - cur.atomMouth.transform.TransformPoint(GetOffset("Mouth"))).magnitude;
                                        if (_tmpPotentialDistance < potentialMouthTargetDistance)
                                        {
                                            potentialMouthTargetDistance = _tmpPotentialDistance;
                                            MouthTargetType="testes";
                                        }
                                    }
                                }


                                if (potentialTarget.IsFemale && !_PenisGraspAnyGenderEnabledJSON.val)
                                {
                                    //mouth lick nipple
                                    potentialMouthTarget = potentialTarget.rNippleControl;
                                    _tmpPotentialDistance=(potentialMouthTarget.transform.position - cur.atomMouth.transform.TransformPoint(GetOffset("Mouth"))).magnitude;
                                    if (_tmpPotentialDistance < potentialMouthTargetDistance)
                                    {
                                        potentialMouthTargetDistance = _tmpPotentialDistance;
                                        MouthTargetType="nipple";
                                    }
                                    potentialMouthTarget = potentialTarget.lNippleControl;
                                    _tmpPotentialDistance=(potentialMouthTarget.transform.position - cur.atomMouth.transform.TransformPoint(GetOffset("Mouth"))).magnitude;
                                    if (_tmpPotentialDistance < potentialMouthTargetDistance)
                                    {
                                        potentialMouthTargetDistance = _tmpPotentialDistance;
                                        MouthTargetType="nipple";
                                    }
                                    potentialMouthTarget = potentialTarget.VaginaTrigger;
                                    _tmpPotentialDistance=(potentialMouthTarget.transform.position - cur.atomMouth.transform.TransformPoint(GetOffset("Vagina"))).magnitude;
                                    if (_tmpPotentialDistance < potentialMouthTargetDistance)
                                    {
                                        potentialMouthTargetDistance = _tmpPotentialDistance;
                                        MouthTargetType="vagina";
                                    }

                                    //hand grab nipple
                                    potentialRHandTarget = potentialTarget.rNippleControl;
                                    _tmpPotentialDistance=(potentialRHandTarget.transform.position - cur.atomRHand.transform.TransformPoint(GetOffset("rHand"))).magnitude;
                                    if (_tmpPotentialDistance < potentialRHandTargetDistance)
                                    {
                                        potentialRHandTargetDistance = _tmpPotentialDistance;
                                        rHandTargetType="nipple";
                                        rHandTargetPoint = potentialRHandTarget.transform.position;
                                    }
                                    potentialRHandTarget = potentialTarget.lNippleControl;
                                    _tmpPotentialDistance=(potentialRHandTarget.transform.position - cur.atomRHand.transform.TransformPoint(GetOffset("rHand"))).magnitude;
                                    if (_tmpPotentialDistance < potentialRHandTargetDistance)
                                    {
                                        potentialRHandTargetDistance = _tmpPotentialDistance;
                                        rHandTargetType="nipple";
                                        rHandTargetPoint = potentialRHandTarget.transform.position;
                                    }
                                    potentialLHandTarget = potentialTarget.rNippleControl;
                                    _tmpPotentialDistance=(potentialLHandTarget.transform.position - cur.atomLHand.transform.TransformPoint(GetOffset("lHand"))).magnitude;
                                    if (_tmpPotentialDistance < potentialLHandTargetDistance)
                                    {
                                        potentialLHandTargetDistance = _tmpPotentialDistance;
                                        lHandTargetType="nipple";
                                        lHandTargetPoint = potentialLHandTarget.transform.position;
                                    }
                                    potentialLHandTarget = potentialTarget.lNippleControl;
                                    _tmpPotentialDistance=(potentialLHandTarget.transform.position - cur.atomLHand.transform.TransformPoint(GetOffset("lHand"))).magnitude;
                                    if (_tmpPotentialDistance < potentialLHandTargetDistance)
                                    {
                                        potentialLHandTargetDistance = _tmpPotentialDistance;
                                        lHandTargetType="nipple";
                                        lHandTargetPoint = potentialLHandTarget.transform.position;
                                    }

                                    if(_handGraspEnabledJSON.val)
                                    {
                                        potentialRHandTarget = potentialTarget.VaginaTrigger;
                                        potentialLHandTarget = potentialTarget.VaginaTrigger;
                                        _tmpPotentialDistance = (potentialRHandTarget.transform.TransformPoint(GetOffset("Vagina")) - cur.atomRHand.transform.TransformPoint(GetOffset("rHand"))).magnitude;
                                        _tmpPotentialDistance2 = (potentialLHandTarget.transform.TransformPoint(GetOffset("Vagina")) - cur.atomLHand.transform.TransformPoint(GetOffset("lHand"))).magnitude;

                                        if (_tmpPotentialDistance < potentialRHandTargetDistance && _tmpPotentialDistance < _tmpPotentialDistance2 && IsTargetInCylinder(cur.atomRHand.transform, GetOffset("rHand"), potentialRHandTarget.transform, GetOffset("Vagina")))
                                        {
                                            potentialRHandTargetDistance = _tmpPotentialDistance;
                                            rHandTargetPoint = potentialRHandTarget.transform.TransformPoint(GetOffset("Vagina"));
                                            rHandTargetType="vagina_" + PickVaginaStyle(cur.fingersR, cur.atomRHand, potentialRHandTarget.transform, potentialTarget.PersonAtom);
                                        }
                                        else if (_tmpPotentialDistance2 < potentialLHandTargetDistance && IsTargetInCylinder(cur.atomLHand.transform, GetOffset("lHand"), potentialLHandTarget.transform, GetOffset("Vagina")))
                                        {
                                            potentialLHandTargetDistance = _tmpPotentialDistance2;
                                            lHandTargetPoint = potentialLHandTarget.transform.TransformPoint(GetOffset("Vagina"));
                                            lHandTargetType="vagina_" + PickVaginaStyle(cur.fingersL, cur.atomLHand, potentialLHandTarget.transform, potentialTarget.PersonAtom);
                                        }
                                    }
                                }

                                if (potentialTarget.PersonAtom.type == "Person" && potentialTarget.PersonAtom != cur.PersonAtom)
                                {
                                    //kiss
                                    _tmpPotentialDistance=(potentialTarget.atomMouth.transform.TransformPoint(GetOffset("Vagina")) - cur.atomMouth.transform.TransformPoint(GetOffset("Vagina"))).magnitude;
                                    if (_tmpPotentialDistance < potentialMouthTargetDistance)
                                    {
                                        potentialMouthTargetDistance = _tmpPotentialDistance;
                                        MouthTargetType="mouth";
                                    }
                                }

                                if (potentialTarget.PersonAtom.type == "Person")
                                {
                                    //Toe Suck
                                    _tmpPotentialDistance=(potentialTarget.atomRToes.transform.TransformPoint(GetOffset("Toe")) - cur.atomMouth.transform.TransformPoint(GetOffset("Mouth"))).magnitude;
                                    if (_tmpPotentialDistance < potentialMouthTargetDistance)
                                    {
                                        potentialMouthTargetDistance = _tmpPotentialDistance;
                                        MouthTargetType="mouth";
                                    }
                                    _tmpPotentialDistance=(potentialTarget.atomLToes.transform.TransformPoint(GetOffset("Toe")) - cur.atomMouth.transform.TransformPoint(GetOffset("Mouth"))).magnitude;
                                    if (_tmpPotentialDistance < potentialMouthTargetDistance)
                                    {
                                        potentialMouthTargetDistance = _tmpPotentialDistance;
                                        MouthTargetType="mouth";
                                    }

                                    //grab hips
                                    _tmpPotentialDistance=(cur.atomRHand.transform.TransformPoint(GetOffset("rHand")) - potentialTarget.atomRThigh.transform.position).magnitude;
                                    if (_tmpPotentialDistance < potentialRHandTargetDistance)
                                    {
                                        potentialRHandTargetDistance = _tmpPotentialDistance;
                                        rHandTargetType="hip";
                                        rHandTargetPoint = potentialTarget.atomRThigh.transform.position;
                                    }
                                    _tmpPotentialDistance=(cur.atomRHand.transform.TransformPoint(GetOffset("rHand")) - potentialTarget.atomLThigh.transform.position).magnitude;
                                    if (_tmpPotentialDistance < potentialRHandTargetDistance)
                                    {
                                        potentialRHandTargetDistance = _tmpPotentialDistance;
                                        rHandTargetType="hip";
                                        rHandTargetPoint = potentialTarget.atomLThigh.transform.position;
                                    }
                                    _tmpPotentialDistance=(cur.atomLHand.transform.TransformPoint(GetOffset("lHand")) - potentialTarget.atomRThigh.transform.position).magnitude;
                                    if (_tmpPotentialDistance < potentialLHandTargetDistance)
                                    {
                                        potentialLHandTargetDistance = _tmpPotentialDistance;
                                        lHandTargetType="hip";
                                        lHandTargetPoint = potentialTarget.atomRThigh.transform.position;
                                    }
                                    _tmpPotentialDistance=(cur.atomLHand.transform.TransformPoint(GetOffset("lHand")) - potentialTarget.atomLThigh.transform.position).magnitude;
                                    if (_tmpPotentialDistance < potentialLHandTargetDistance)
                                    {
                                        potentialLHandTargetDistance = _tmpPotentialDistance;
                                        lHandTargetType="hip";
                                        lHandTargetPoint = potentialTarget.atomLThigh.transform.position;
                                    }
                                }
                            }
                        }

                        if(_disableFingerControlPossessJSON.val)
                        {
                            if (potentialRHandTargetDistance < (_minTargetDistanceJSON.val * 0.01f))
                            {
                                SetAllowPossessFingerControl(cur.PersonAtom, "RightHandControl", ((rHandTargetType=="nipple" || rHandTargetType=="hip") ? _enablePossessTitGrabJSON.val : false));
                            } 
                            else
                            {
                                SetAllowPossessFingerControl(cur.PersonAtom, "RightHandControl", true);
                            }
                            if(potentialLHandTargetDistance < (_minTargetDistanceJSON.val * 0.01f))
                            {
                                SetAllowPossessFingerControl(cur.PersonAtom, "LeftHandControl", ((lHandTargetType=="nipple" || lHandTargetType=="hip") ? _enablePossessTitGrabJSON.val : false));
                            } 
                            else
                            {
                                SetAllowPossessFingerControl(cur.PersonAtom, "LeftHandControl", true);
                            }
                        }

                        ///////////////////////
                        // DO THE MORPHING
                        ///////////////////////

                        //Tick all Lerps forwards
                        // DoTimerTicks();

                        //fingers left
                        // speed is used as a PingPong length, so keep it above zero (zero gives NaN)
                        if (Mathf.PingPong(cur.fingers_left_timer, Mathf.Max(cur.fingers_idle_left_speed, 0.01f)) < 0.1f)
                        {
                            cur.fingers_idle_left_lerpValue = UnityEngine.Random.Range(_idle_fingers_move_amountJSON.val/2, _idle_fingers_move_amountJSON.val);
                            cur.fingers_idle_left_speed = Mathf.Max(UnityEngine.Random.Range(_idle_fingers_speedJSON.val/2, _idle_fingers_speedJSON.val), 0.01f);
                        }
                        cur.fingers_left_timer = Mathf.Repeat(cur.fingers_left_timer + Time.deltaTime * fingers_idle_speed, 1000f);

                        //fingers right
                        if (Mathf.PingPong(cur.fingers_right_timer, Mathf.Max(cur.fingers_idle_right_speed, 0.01f)) < 0.1f)
                        {
                            cur.fingers_idle_right_lerpValue = UnityEngine.Random.Range(_idle_fingers_move_amountJSON.val/2, _idle_fingers_move_amountJSON.val);
                            cur.fingers_idle_right_speed = Mathf.Max(UnityEngine.Random.Range(_idle_fingers_speedJSON.val/2, _idle_fingers_speedJSON.val), 0.01f);
                        }
                        cur.fingers_right_timer = Mathf.Repeat(cur.fingers_right_timer + Time.deltaTime * fingers_idle_speed, 1000f);

                        //Grabs (finger bones): penis / nipple / testes, then vagina fingering
                        if (_handGraspEnabledJSON.val)
                        {
                            float minDistance = _minTargetDistanceJSON.val * 0.01f;
                            if (potentialRHandTargetDistance < minDistance) ApplyGraspTargets(cur.fingersR, rHandTargetType, potentialRHandTargetDistance);
                            if (potentialLHandTargetDistance < minDistance) ApplyGraspTargets(cur.fingersL, lHandTargetType, potentialLHandTargetDistance);

                            //Idle hands (finger bones). With idle disabled no target is set, so the fingers ease back to rest and the hand returns to morph mode
                            if((rHandTargetType == "none" || rHandTargetType == "hip"))
                            {
                                if (_handIdleEnabledJSON.val)
                                {
                                    SetIdleFingerTargets(cur.fingersR, cur.fingers_idle_right_lerpValue, move_speed_right);
                                }
                            }
                            if((lHandTargetType == "none" || lHandTargetType == "hip"))
                            {
                                if (_handIdleEnabledJSON.val)
                                {
                                    SetIdleFingerTargets(cur.fingersL, cur.fingers_idle_left_lerpValue, move_speed_left);
                                }
                            }
                        }

                        // smooth the finger targets and write them to the hand's finger joints
                        // (runs even with hand grasp disabled so fingers are handed back cleanly)
                        if (cur.fingersR != null)
                        {
                            cur.fingersR.lastTarget = rHandTargetType;
                            cur.fingersR.lastDistance = potentialRHandTargetDistance;
                            cur.fingersR.lastTargetPoint = rHandTargetPoint;
                            cur.fingersR.lastHandPoint = cur.atomRHand.transform.TransformPoint(GetOffset("rHand"));
                            cur.fingersR.hasPoints = true;
                        }
                        if (cur.fingersL != null)
                        {
                            cur.fingersL.lastTarget = lHandTargetType;
                            cur.fingersL.lastDistance = potentialLHandTargetDistance;
                            cur.fingersL.lastTargetPoint = lHandTargetPoint;
                            cur.fingersL.lastHandPoint = cur.atomLHand.transform.TransformPoint(GetOffset("lHand"));
                            cur.fingersL.hasPoints = true;
                        }
                        UpdateFingerBones(ref cur);
                        
                        //SuperController.LogMessage("rHandTargetType " + rHandTargetType);
                        //Mouth
                        if (potentialMouthTargetDistance < (_minTargetDistanceJSON.val * 0.01f))
                        {
                            float mouth_open_a = _mouthOpenRangeJSON.val - _morpheChangeRangeJSON.val;
                            float mouth_open_b = _mouthOpenRangeJSON.val + _morpheChangeRangeJSON.val;
                            float mouth_suck_a = _suckRangeJSON.val - _morpheChangeRangeJSON.val;
                            float mouth_suck_b = _suckRangeJSON.val + _morpheChangeRangeJSON.val;
                            nipple_suck_animation_offset=0;
                            if (MouthTargetType == "nipple")
                            {
                                nipple_suck_animation_offset=0.35f;
                                mouth_open_a -= nipple_mouth_offset;
                                mouth_open_b -= nipple_mouth_offset;
                                mouth_suck_a -= nipple_suck_offset;
                                mouth_suck_b -= nipple_suck_offset;
                            }
                            if (MouthTargetType == "mouth")
                            {
                                nipple_suck_animation_offset=0.35f;
                                mouth_open_a -= mouth_mouth_offset;
                                mouth_open_b -= mouth_mouth_offset;
                                mouth_suck_a -= mouth_suck_offset;
                                mouth_suck_b -= mouth_suck_offset;
                            }
                            if (MouthTargetType == "vagina")
                            {
                                nipple_suck_animation_offset=0.35f;
                                mouth_open_a += vag_mouth_offset;
                                mouth_open_b += vag_mouth_offset;
                                mouth_suck_a += vag_suck_offset;
                                mouth_suck_b += vag_suck_offset;
                            }

                            // both ramps run from 0 at the range up to the larger of the two max amounts, two change ranges closer
                            float mouthRampMax = Mathf.Max(BJ_DX_Mouth_Suck_Shape_1_AMOUNT_JSON.val, Mouth_Open_Wide_Amount_JSON.val);
                            float mouthOpenAmount = -(potentialMouthTargetDistance-mouth_open_a)/(mouth_open_b-mouth_open_a) * mouthRampMax;
                            mouth_amount = Mathf.Clamp(-(potentialMouthTargetDistance - mouth_suck_a)/(mouth_suck_b-mouth_suck_a) * mouthRampMax, 0.0f, 3.0f);
                            if(_TongueLickRangePointEnabledJSON.val)
                            {
                                if (MouthTargetType == "penis" || MouthTargetType == "testes" || MouthTargetType == "vagina")
                                {
                                    tongue_amount = MorphAmount(potentialMouthTargetDistance, _tonguePenisLickRangeJSON.val, _morpheChangeRangeJSON.val);
                                } else if (MouthTargetType == "nipple"){
                                    tongue_amount = MorphAmount(potentialMouthTargetDistance, _tongueNippleLickRangeJSON.val, _morpheNippleChangeRangeJSON.val);
                                } else {
                                    tongue_amount = MorphAmount(potentialMouthTargetDistance, _tongueMouthKissRangeJSON.val, _morpheNippleChangeRangeJSON.val);
                                }
                            }else{
                                tongue_amount = mouth_amount;
                            }
                            if (_lipsSuckEnabledJSON.val)
                            {
                                if (MouthTargetType != "vagina")
                                {
                                    cur.Mouth_Wide_Open.morphValue = DoMorphValue(mouthOpenAmount,Mouth_Open_Wide_Amount_JSON.val);
                                }
                                if (MouthTargetType != "mouth")
                                {
                                    cur.BJ_DX_Mouth_Open_Shape.morphValue = DoMorphValue(mouth_amount,BJ_DX_Mouth_Suck_Shape_1_AMOUNT_JSON.val);
                                    cur.BJ_DX_Mouth_Suck_Shape_1.morphValue = DoMorphValue(mouth_amount,BJ_DX_Mouth_Suck_Shape_1_AMOUNT_JSON.val);

                                    if(_ExtraBJBulgeMorphEnabledJSON.val)
                                    {
                                        cur.BJ_DX_Cheek_Corner_Bulge_L.morphValue = DoMorphValue(mouth_amount,BJ_DX_Mouth_Suck_Shape_1_AMOUNT_JSON.val);
                                        cur.BJ_DX_Cheek_Corner_Bulge_R.morphValue = DoMorphValue(mouth_amount,BJ_DX_Mouth_Suck_Shape_1_AMOUNT_JSON.val);
                                    }
                                    if(_ExtraBJCornerMorphEnabledJSON.val)
                                    {
                                        cur.BJ_DX_Mouth_Corner_Depth_L.morphValue = DoMorphValue(mouth_amount/2,BJ_DX_Mouth_Suck_Shape_1_AMOUNT_JSON.val/2);
                                        cur.BJ_DX_Mouth_Corner_Depth_R.morphValue = DoMorphValue(mouth_amount/2,BJ_DX_Mouth_Suck_Shape_1_AMOUNT_JSON.val/2);
                                        cur.BJ_DX_Mouth_Corner_Height_L.morphValue = DoMorphValue(mouth_amount,BJ_DX_Mouth_Suck_Shape_1_AMOUNT_JSON.val);
                                        cur.BJ_DX_Mouth_Corner_Height_R.morphValue = DoMorphValue(mouth_amount,BJ_DX_Mouth_Suck_Shape_1_AMOUNT_JSON.val);
                                        cur.BJ_DX_Cheek_Corner_Width_L.morphValue = DoMorphValue(mouth_amount*4,BJ_DX_Mouth_Suck_Shape_1_AMOUNT_JSON.val);
                                        cur.BJ_DX_Cheek_Corner_Width_R.morphValue = DoMorphValue(mouth_amount*4,BJ_DX_Mouth_Suck_Shape_1_AMOUNT_JSON.val);
                                    }
                                    if (cur.IsFemale)
                                    {
                                        cur.Lips_Close.morphValue = DoMorphValue(mouth_amount,lips_close_amountJSON.val);
                                        cur.Lip_Bottom_UP.morphValue = DoMorphValue(mouth_amount,Mathf.Abs(lips_close_amountJSON.val/2));
                                    }
                                }
                            }

                            //lips suck animation
                            if (_lips2ndAnimationEnabledJSON.val)
                            {
                                cur.BJ_DX_Mouth_Suck_Shape_2.morphValue = DoMorphValue(BJ_lerpValue*mouth_amount,BJ_DX_Mouth_Suck_Shape_2_minmaxJSON.val + nipple_suck_animation_offset);
                                cur.BJ_DX_Kiss_2.morphValue = DoMorphValue(BJ_lerpValue*mouth_amount,BJ_DX_Mouth_Suck_Shape_2_minmaxJSON.val + nipple_suck_animation_offset);
                            }
                            if (_TonguePlayEnabledJSON.val)
                            {
                                //cock / testes lick
                                if (MouthTargetType == "penis" || MouthTargetType == "testes")
                                {
                                    cur.Tongue_Side_Side.morphValue =  Mathf.Clamp((Tongue_lerpValue)*tongue_amount, -Tongue_side_minmaxJSON.val, Tongue_side_minmaxJSON.val);
                                    cur.Tongue_Bend.morphValue =  Mathf.Clamp((Tongue_lerpValue2 * tongue_amount), -0.4f, 0.4f);
                                    cur.Tongue_In_Out.morphValue =  Mathf.Clamp(Tongue_inout_lerpValue * (-tongue_amount*2), -Tongue_in_out_minmaxJSON.val, 1);
                                    cur.Tongue_Thickness.morphValue =  Mathf.Clamp(tongue_amount, 0f, 0.3f);
                                    cur.Tongue_Narrow_Wide.morphValue =  Mathf.Clamp(-1+tongue_amount, -1f, 0.0f);
                                }
                                if (MouthTargetType == "nipple")
                                {
                                    cur.Tongue_Side_Side.morphValue =  Mathf.Clamp((Tongue_lerpValue)*tongue_amount, -Tongue_side_minmaxJSON.val, Tongue_side_minmaxJSON.val);
                                    cur.Tongue_Bend.morphValue =  Mathf.Clamp((Tongue_lerpValue2 * tongue_amount), -0.4f, 0.4f);
                                    cur.Tongue_In_Out.morphValue =  Mathf.Clamp(Tongue_inout_lerpValue * (-tongue_amount*2), -Tongue_in_out_minmaxJSON.val, 0);
                                    cur.Tongue_Thickness.morphValue =  Mathf.Clamp(tongue_amount, 0f, 0.3f);
                                    cur.Tongue_Narrow_Wide.morphValue =  Mathf.Clamp(-1+tongue_amount, -1f, 0.0f);
                                }
                                //Vingina lick
                                if (MouthTargetType == "vagina")
                                {
                                    //SuperController.LogMessage("Tongue_inout_lerpValue " + Tongue_inout_lerpValue + " tongue_amount " + tongue_amount);
                                    cur.Tongue_Side_Side.morphValue =  Mathf.Clamp((Tongue_lerpValue)*tongue_amount, -Tongue_side_minmaxJSON.val/2, Tongue_side_minmaxJSON.val/2);
                                    cur.Tongue_Bend.morphValue =  Mathf.Clamp((Tongue_lerpValue2 * tongue_amount), -0.8f, 0.8f);
                                    cur.Tongue_In_Out.morphValue =  Mathf.Clamp(Tongue_inout_lerpValue * (-tongue_amount*2), -Tongue_in_out_minmaxJSON.val-1, 0);
                                    cur.Tongue_Thickness.morphValue =  Mathf.Clamp(tongue_amount, 0f, 0.3f);
                                    cur.Tongue_Narrow_Wide.morphValue =  Mathf.Clamp(-1+tongue_amount, -1f, 0.0f);
                                }
                                //Mouth Kiss
                                if (MouthTargetType == "mouth")
                                {
                                    cur.Tongue_Side_Side.morphValue =  Mathf.Clamp((Kissing_lerpValue)*mouth_amount, -Tongue_side_minmaxJSON.val/4f, Tongue_side_minmaxJSON.val/4f);
                                    cur.Tongue_Bend.morphValue =  Mathf.Clamp((Kissing_lerpValue2 * mouth_amount), -0.2f, 0.2f);
                                    cur.Tongue_In_Out.morphValue =  Mathf.Clamp(Tongue_inout_lerpValue * (-tongue_amount*2), -Tongue_in_out_minmaxJSON.val, 0f);
                                    cur.Tongue_Thickness.morphValue =  Mathf.Clamp(mouth_amount, 0f, 0.3f);
                                    cur.Tongue_Narrow_Wide.morphValue =  Mathf.Clamp(-1+mouth_amount, -1f, 0.0f);
                                }
                            }
                        }
                        else
                        {
                            // target left range - fade mouth morphs out so they don't stay stuck on the last value
                            DecayMouthMorphs(ref cur);
                        }
                        if (potentialChestTargetDistance < (_minTargetDistanceJSON.val * 0.01f) && ChestTargetType == "penis" && _titFuckEnabledJSON.val)
                        {
                            float tfAmount = DoMorphValue(GraspAmount(potentialChestTargetDistance, _ChestTFRangeJSON.val) * _ChestTFAmountJSON.val, _ChestTFAmountJSON.val);
                            cur.TJ15.morphValue = tfAmount;
                            cur.TJ334.morphValue = tfAmount;
                        }
                        else if (cur.IsFemale && _titFuckEnabledJSON.val)
                        {
                            cur.TJ15.morphValue = DoMorphToZeroValue(cur.TJ15.morphValue);
                            cur.TJ334.morphValue = DoMorphToZeroValue(cur.TJ334.morphValue);
                        }

                        cur.lHandPosOld = cur.atomLHand.transform.TransformPoint(GetOffset("lHand"));
                        cur.rHandPosOld = cur.atomRHand.transform.TransformPoint(GetOffset("rHand"));
                        ListOfPersonAtoms[i] = cur;
                    }
                }
            }
            catch (Exception e)
            {
                SuperController.LogError($"{nameof(DiviningLipsAndHands)}.{nameof(FixedUpdate)}: {e}");
            }
        }
    }
}

} // namespace ToumeiHitsuji end
