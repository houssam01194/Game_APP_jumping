#if UNITY_EDITOR
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace JumpingSquat.EditorTools
{
    /// <summary>
    /// Menu "Runner > Build Everything": configures Maroua's FBX imports, creates the Animator,
    /// obstacle/player prefabs, the Game scene with its UI, MediaPipe settings for iOS and
    /// the iOS Player Settings. Safe to run again: it only (re)creates files under Assets/_Game.
    /// Existing work (Samples, SampleScene, Art FBX files) is never deleted.
    /// </summary>
    public static class RunnerSetup
    {
        const string Art = "Assets/Art/Runner";
        const string Env = Art + "/Environment";
        const string Root = "Assets/_Game";
        const string CharacterFbx = Art + "/Runner_Character.fbx";
        const string ControllerPath = Root + "/Animation/Runner.controller";
        const string ScenePath = Root + "/Scenes/Game.unity";

        [MenuItem("Runner/Build Everything", priority = 0)]
        public static void BuildEverything()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            try
            {
                EditorUtility.DisplayProgressBar("Runner", "Configuring imports...", 0.1f);
                ConfigureImports();
                EditorUtility.DisplayProgressBar("Runner", "Animator...", 0.3f);
                var controller = BuildAnimator();
                EditorUtility.DisplayProgressBar("Runner", "Prefabs...", 0.45f);
                BuildPrefabs(controller);
                EditorUtility.DisplayProgressBar("Runner", "MediaPipe settings...", 0.6f);
                var bootstrap = BuildMediaPipeSettings();
                EditorUtility.DisplayProgressBar("Runner", "Player settings...", 0.7f);
                ConfigurePlayerSettings();
                EditorUtility.DisplayProgressBar("Runner", "Scene + UI...", 0.8f);
                BuildScene(bootstrap);
                Debug.Log("[Runner] Build Everything finished. Open Assets/_Game/Scenes/Game.unity and press Play.");
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        [MenuItem("Runner/Build iOS Xcode Project", priority = 20)]
        public static void BuildIOS()
        {
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.iOS, BuildTarget.iOS))
            {
                EditorUtility.DisplayDialog("iOS Build Support missing",
                    "Install the 'iOS Build Support' module for Unity 6000.7.0f1 in Unity Hub (Installs > ... > Add modules), then try again.", "OK");
                return;
            }
            if (!File.Exists(ScenePath)) BuildEverything();
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.iOS &&
                !EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.iOS, BuildTarget.iOS))
            {
                Debug.LogError("[Runner] Could not switch to iOS");
                return;
            }
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = "Builds/iOS",
                target = BuildTarget.iOS,
                targetGroup = BuildTargetGroup.iOS,
                options = BuildOptions.None
            });
            var r = report.summary.result;
            string full = Path.GetFullPath("Builds/iOS");
            bool ok = r == UnityEditor.Build.Reporting.BuildResult.Succeeded && report.summary.totalErrors == 0
                      && Directory.Exists(full) && Directory.GetDirectories(full, "*.xcodeproj").Length > 0;
            if (ok)
            {
                Debug.Log($"[Runner] iOS Xcode project ready: {full}");
                EditorUtility.RevealInFinder(Path.Combine(full, "Unity-iPhone.xcodeproj"));
            }
            else
                Debug.LogError($"[Runner] iOS build FAILED ({r}, {report.summary.totalErrors} errors). If it says 'iOS not supported', restart Unity after installing iOS Build Support.");
        }

        // ==================================================================== imports

        static void ConfigureImports()
        {
            Dirs();
            {
                // Character: Generic rig (no hand bones -> Humanoid is not possible), loop Idle + Run
                var ch = (ModelImporter)AssetImporter.GetAtPath(CharacterFbx);
                if (ch == null) throw new System.Exception($"Missing {CharacterFbx}. Copy Maroua's Art folder first.");
                ch.animationType = ModelImporterAnimationType.Generic;
                ch.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                ch.importAnimation = true;
                ch.importCameras = ch.importLights = false;
                ch.SaveAndReimport();
                var clips = ch.defaultClipAnimations;
                foreach (var c in clips)
                {
                    string n = Short(c.name);
                    c.name = n;
                    c.loopTime = n == "Idle" || n == "Run";
                    c.lockRootHeightY = c.lockRootPositionXZ = c.lockRootRotation = true;
                }
                ch.clipAnimations = clips;
                ch.SaveAndReimport();
            }

            AssetDatabase.StartAssetEditing();
            try
            {
                // Environment: static meshes
                foreach (var path in AssetDatabase.FindAssets("t:Model", new[] { Env })
                             .Select(AssetDatabase.GUIDToAssetPath))
                {
                    var mi = (ModelImporter)AssetImporter.GetAtPath(path);
                    mi.animationType = ModelImporterAnimationType.None;
                    mi.importAnimation = false;
                    mi.importCameras = mi.importLights = false;
                    mi.SaveAndReimport();
                }
            }
            finally { AssetDatabase.StopAssetEditing(); }

            // Textures are embedded in the FBX files: extract them once so URP materials get them
            const string texDir = Art + "/Textures";
            if (!AssetDatabase.IsValidFolder(texDir))
            {
                AssetDatabase.CreateFolder(Art, "Textures");
                foreach (var path in AssetDatabase.FindAssets("t:Model", new[] { Art }).Select(AssetDatabase.GUIDToAssetPath))
                    ((ModelImporter)AssetImporter.GetAtPath(path)).ExtractTextures(texDir);
                AssetDatabase.Refresh();
                foreach (var path in AssetDatabase.FindAssets("t:Model", new[] { Art }).Select(AssetDatabase.GUIDToAssetPath))
                    AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            }

            // Textures: mobile friendly
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var path in AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets/Art" })
                             .Select(AssetDatabase.GUIDToAssetPath))
                {
                    if (!(AssetImporter.GetAtPath(path) is TextureImporter ti)) continue;
                    ti.maxTextureSize = 2048;
                    ti.SetPlatformTextureSettings(new TextureImporterPlatformSettings
                    {
                        name = "iPhone", overridden = true, maxTextureSize = 2048,
                        format = TextureImporterFormat.ASTC_6x6
                    });
                    ti.SaveAndReimport();
                }
            }
            finally { AssetDatabase.StopAssetEditing(); }
            AssetDatabase.Refresh();
        }

        static string Short(string clipName)
        {
            int i = clipName.LastIndexOf('|');
            return i >= 0 ? clipName.Substring(i + 1) : clipName;
        }

        // ==================================================================== animator

        static AnimatorController BuildAnimator()
        {
            var clips = AssetDatabase.LoadAllAssetsAtPath(CharacterFbx).OfType<AnimationClip>()
                .Where(c => !c.name.StartsWith("__preview")).ToArray();
            if (clips.Length == 0) throw new System.Exception("No animation clips found in Runner_Character.fbx");

            AssetDatabase.DeleteAsset(ControllerPath);
            var ctrl = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            var sm = ctrl.layers[0].stateMachine;
            AnimatorState idle = null;
            foreach (var name in new[] { "Idle", "Run", "Squat", "Jump", "Landing", "Hit" })
            {
                var clip = clips.FirstOrDefault(c => Short(c.name) == name)
                           ?? clips.FirstOrDefault(c => c.name.Contains(name));
                var st = sm.AddState(name);
                st.motion = clip;
                if (clip == null) Debug.LogWarning($"[Runner] Clip '{name}' not found");
                if (name == "Idle") idle = st;
            }
            sm.defaultState = idle;
            EditorUtility.SetDirty(ctrl);
            AssetDatabase.SaveAssets();
            Debug.Log($"[Runner] Animator created with clips: {string.Join(", ", clips.Select(c => c.name))}");
            return ctrl;
        }

        // ==================================================================== prefabs

        static void BuildPrefabs(AnimatorController controller)
        {
            ObstaclePrefab("Obstacle_Rock", ObstacleAction.Jump, new Vector3(0, 0.4f, 0), new Vector3(0.9f, 0.8f, 0.8f));
            ObstaclePrefab("Prop_TrafficCone", ObstacleAction.Jump, new Vector3(0, 0.35f, 0), new Vector3(0.5f, 0.7f, 0.4f), "Obstacle_Cone");
            // Barrier: posts at x = +/-0.9, bar from 1.25 m to 1.71 m -> must squat under it
            ObstaclePrefab("Obstacle_SquatBarrier", ObstacleAction.Squat, new Vector3(0, 0.9f, 0), new Vector3(1.8f, 1.8f, 0.4f));

            // Player
            var player = new GameObject("Player");
            var capsule = player.AddComponent<CapsuleCollider>();
            capsule.radius = 0.3f; capsule.height = 1.8f; capsule.center = new Vector3(0, 0.9f, 0);
            var rb = player.AddComponent<Rigidbody>();
            rb.isKinematic = true; rb.useGravity = false;
            var model = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(CharacterFbx));
            model.name = "Model";
            model.transform.SetParent(player.transform, false);
            var anim = model.GetComponent<Animator>();
            if (anim == null) anim = model.AddComponent<Animator>();
            anim.runtimeAnimatorController = controller;
            anim.applyRootMotion = false;
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            var pc = player.AddComponent<PlayerController>();
            player.AddComponent<CollisionController>();
            var so = new SerializedObject(pc);
            so.FindProperty("animator").objectReferenceValue = anim;
            so.FindProperty("model").objectReferenceValue = model.transform;
            so.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SaveAsPrefabAsset(player, Root + "/Prefabs/Player.prefab");
            Object.DestroyImmediate(player);
        }

        static void ObstaclePrefab(string fbxName, ObstacleAction action, Vector3 center, Vector3 size, string prefabName = null)
        {
            var src = AssetDatabase.LoadAssetAtPath<GameObject>($"{Env}/{fbxName}.fbx");
            if (src == null) { Debug.LogWarning($"[Runner] Missing {fbxName}.fbx"); return; }
            var root = new GameObject(prefabName ?? fbxName);
            var m = (GameObject)PrefabUtility.InstantiatePrefab(src);
            m.transform.SetParent(root.transform, false);
            var box = root.AddComponent<BoxCollider>();
            box.isTrigger = true; box.center = center; box.size = size;
            root.AddComponent<Obstacle>().requiredAction = action;
            PrefabUtility.SaveAsPrefabAsset(root, $"{Root}/Prefabs/{root.name}.prefab");
            Object.DestroyImmediate(root);
        }

        // ==================================================================== mediapipe

        static GameObject BuildMediaPipeSettings()
        {
            // Copy the sample AppSettings and switch it to StreamingAssets (required on iPhone)
            string src = AssetDatabase.FindAssets("AppSettings t:ScriptableObject")
                .Select(AssetDatabase.GUIDToAssetPath).FirstOrDefault(p => p.Contains("MediaPipe Unity Plugin"));
            if (src == null) throw new System.Exception("Sample AppSettings.asset not found");
            string dst = Root + "/MediaPipe/AppSettings_Game.asset";
            if (AssetDatabase.LoadMainAssetAtPath(dst) == null) AssetDatabase.CopyAsset(src, dst);
            var settings = AssetDatabase.LoadMainAssetAtPath(dst);
            var so = new SerializedObject(settings);
            so.FindProperty("_assetLoaderType").intValue = 0;          // enum: StreamingAssets = 0
            so.FindProperty("_preferredDefaultWebCamWidth").intValue = 640; // fast enough for pose
            so.ApplyModifiedPropertiesWithoutUndo();

            if (!File.Exists("Assets/StreamingAssets/pose_landmarker_full.bytes"))
                Debug.LogError("[Runner] Assets/StreamingAssets/pose_landmarker_full.bytes is missing");

            var go = new GameObject("Bootstrap");
            var b = go.AddComponent<Mediapipe.Unity.Sample.Bootstrap>();
            var bso = new SerializedObject(b);
            bso.FindProperty("_appSettings").objectReferenceValue = settings;
            bso.ApplyModifiedPropertiesWithoutUndo();
            var prefab = PrefabUtility.SaveAsPrefabAsset(go, Root + "/MediaPipe/GameBootstrap.prefab");
            Object.DestroyImmediate(go);
            return prefab;
        }

        // ==================================================================== player settings

        static void ConfigurePlayerSettings()
        {
            PlayerSettings.companyName = "GameAppJumping";
            PlayerSettings.productName = "Squat Runner";
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.iOS, "com.gameappjumping.squatrunner");
            PlayerSettings.iOS.cameraUsageDescription =
                "The camera detects your jumping squats so your body controls the runner. Video stays on your phone.";
            PlayerSettings.iOS.targetOSVersionString = "16.0";
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;
            PlayerSettings.allowedAutorotateToPortrait = true;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.allowedAutorotateToLandscapeLeft = false;
            PlayerSettings.allowedAutorotateToLandscapeRight = false;
            AssetDatabase.SaveAssets();
        }

        // ==================================================================== scene

        static void BuildScene(GameObject bootstrapPrefab)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // Camera behind the runner, portrait framing
            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            var cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 62f; cam.nearClipPlane = 0.1f; cam.farClipPlane = 120f;
            camGo.transform.position = new Vector3(0, 2.9f, -5.2f);
            camGo.transform.LookAt(new Vector3(0, 1.3f, 6f));
            camGo.AddComponent<AudioListener>();

            var lightGo = new GameObject("Directional Light");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional; light.intensity = 1.3f; light.shadows = LightShadows.Soft;
            light.color = new Color(1f, 0.96f, 0.88f);
            lightGo.transform.rotation = Quaternion.Euler(48, -35, 0);

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogStartDistance = 35; RenderSettings.fogEndDistance = 85;
            RenderSettings.fogColor = new Color(0.74f, 0.83f, 0.92f);
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.75f, 0.8f, 0.9f);
            RenderSettings.ambientEquatorColor = new Color(0.6f, 0.6f, 0.62f);
            RenderSettings.ambientGroundColor = new Color(0.35f, 0.33f, 0.3f);
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = RenderSettings.fogColor;

            // Systems
            var systems = new GameObject("Systems");
            var pdGo = new GameObject("PoseDetectionManager");
            pdGo.transform.SetParent(systems.transform);
            var pd = pdGo.AddComponent<PoseDetectionManager>();
            var pso = new SerializedObject(pd);
            pso.FindProperty("_bootstrapPrefab").objectReferenceValue = bootstrapPrefab;
            pso.ApplyModifiedPropertiesWithoutUndo();

            var gmGo = new GameObject("GameManager");
            gmGo.transform.SetParent(systems.transform);
            var gm = gmGo.AddComponent<GameManager>();

            var audioGo = new GameObject("AudioManager");
            audioGo.transform.SetParent(systems.transform);
            audioGo.AddComponent<AudioSource>();
            var audio = audioGo.AddComponent<AudioManager>();

            var camMgrGo = new GameObject("CameraManager");
            camMgrGo.transform.SetParent(systems.transform);
            var camMgr = camMgrGo.AddComponent<CameraManager>();

            // World
            var envGo = new GameObject("Environment");
            var env = envGo.AddComponent<EnvironmentController>();
            var player = (GameObject)PrefabUtility.InstantiatePrefab(
                AssetDatabase.LoadAssetAtPath<GameObject>(Root + "/Prefabs/Player.prefab"));
            player.transform.position = Vector3.zero;
            var pc = player.GetComponent<PlayerController>();
            var cc = player.GetComponent<CollisionController>();

            var eso = new SerializedObject(env);
            SetArray(eso.FindProperty("roadPrefabs"), Models("Road_Segment", "Road_Segment_Patched", "Road_Segment_Crosswalk"));
            SetArray(eso.FindProperty("leftSidePrefabs"), Models("Street_Side_Left_A", "Street_Side_Left_B"));
            SetArray(eso.FindProperty("rightSidePrefabs"), Models("Street_Side_Right_A", "Street_Side_Right_B"));
            var obs = eso.FindProperty("obstacles");
            var entries = new (string, float)[] { ("Obstacle_Rock", 1f), ("Obstacle_SquatBarrier", 1f), ("Obstacle_Cone", 0.5f) };
            obs.arraySize = entries.Length;
            for (int i = 0; i < entries.Length; i++)
            {
                var e = obs.GetArrayElementAtIndex(i);
                e.FindPropertyRelative("prefab").objectReferenceValue =
                    AssetDatabase.LoadAssetAtPath<GameObject>($"{Root}/Prefabs/{entries[i].Item1}.prefab");
                e.FindPropertyRelative("weight").floatValue = entries[i].Item2;
            }
            eso.FindProperty("collision").objectReferenceValue = cc;
            eso.ApplyModifiedPropertiesWithoutUndo();

            var pcso = new SerializedObject(pc);
            pcso.FindProperty("environment").objectReferenceValue = env;
            pcso.ApplyModifiedPropertiesWithoutUndo();

            var gso = new SerializedObject(gm);
            gso.FindProperty("player").objectReferenceValue = pc;
            gso.FindProperty("collision").objectReferenceValue = cc;
            gso.FindProperty("environment").objectReferenceValue = env;
            gso.ApplyModifiedPropertiesWithoutUndo();

            // UI
            var ui = BuildUI(out var previews, out var cameraErrors);
            ui.audioManager = audio;
            ui.AutoBind();
            EditorUtility.SetDirty(ui);
            var cso = new SerializedObject(camMgr);
            SetArray(cso.FindProperty("previews"), previews);
            SetArray(cso.FindProperty("errorLabels"), cameraErrors);
            cso.ApplyModifiedPropertiesWithoutUndo();

            Dirs();
            EditorSceneManager.SaveScene(scene, ScenePath);
            var list = EditorBuildSettings.scenes.Where(s => s.path != ScenePath).ToList();
            list.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
            foreach (var s in list.Skip(1)) s.enabled = false;
            EditorBuildSettings.scenes = list.ToArray();
        }

        static Object[] Models(params string[] names) =>
            names.Select(n => (Object)AssetDatabase.LoadAssetAtPath<GameObject>($"{Env}/{n}.fbx")).Where(o => o != null).ToArray();

        static void SetArray(SerializedProperty p, Object[] items)
        {
            p.arraySize = items.Length;
            for (int i = 0; i < items.Length; i++) p.GetArrayElementAtIndex(i).objectReferenceValue = items[i];
        }

        static void Dirs()
        {
            foreach (var d in new[] { "Scenes", "Prefabs", "Animation", "MediaPipe" })
                Directory.CreateDirectory($"{Root}/{d}");
            AssetDatabase.Refresh();
        }

        // ==================================================================== UI

        static Font _font;
        static Sprite _round, _knob;
        static readonly Color Dark = new Color(0.06f, 0.07f, 0.10f, 0.92f);
        static readonly Color Shade = new Color(0f, 0f, 0f, 0.55f);
        static readonly Color OrangeC = new Color(1f, 0.55f, 0.12f);
        static readonly Color GreenC = new Color(0.22f, 0.75f, 0.42f);
        static readonly Color BlueC = new Color(0.2f, 0.5f, 0.95f);
        static readonly Color GreyC = new Color(0.25f, 0.27f, 0.32f, 0.95f);

        static UIManager BuildUI(out Object[] previews, out Object[] cameraErrors)
        {
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _round = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
            _knob = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd");

            var es = new GameObject("EventSystem");
            es.AddComponent<EventSystem>();
            var inputModule = System.Type.GetType("UnityEngine.InputSystem.UI.InputSystemUIInputModule, Unity.InputSystem");
            if (inputModule != null) es.AddComponent(inputModule); else es.AddComponent<StandaloneInputModule>();

            var canvasGo = new GameObject("Canvas", typeof(RectTransform));
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1290, 2796); // iPhone 15 Pro Max
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();
            var ui = canvasGo.AddComponent<UIManager>();

            var safe = Stretch(new GameObject("SafeArea", typeof(RectTransform)), canvasGo.transform);
            safe.gameObject.AddComponent<SafeArea>();
            var t = safe.transform;

            // ---------- Menu ----------
            var menu = MakeScreen("menuScreen", t, new Color(0, 0, 0, 0));
            Gradient(menu, true); Gradient(menu, false);
            Label(menu, "title", "SQUAT RUNNER", 130, new Vector2(0.5f, 0.86f), new Vector2(1200, 200), Color.white, FontStyle.Bold);
            Label(menu, "subtitle", "Your body is the controller", 46, new Vector2(0.5f, 0.81f), new Vector2(1100, 80), new Color(1, 1, 1, 0.85f));
            Label(menu, "chooseLabel", "EXERCISE", 36, new Vector2(0.5f, 0.31f), new Vector2(900, 60), new Color(1, 1, 1, 0.7f), FontStyle.Bold);
            Btn(menu, "exerciseButton", "✓  Jumping Squat", GreenC, new Vector2(0.5f, 0.265f), new Vector2(900, 140), 54);
            Label(menu, "lockedLabel", "Lunges  •  Burpees  •  High knees  -  coming soon", 32, new Vector2(0.5f, 0.225f), new Vector2(1100, 60), new Color(1, 1, 1, 0.45f));
            Btn(menu, "playButton", "PLAY", OrangeC, new Vector2(0.5f, 0.13f), new Vector2(900, 190), 86);
            Btn(menu, "settingsButton", "Settings", GreyC, new Vector2(0.84f, 0.955f), new Vector2(330, 110), 40);
            Label(menu, "bestScoreText", "", 40, new Vector2(0.5f, 0.06f), new Vector2(900, 70), new Color(1, 1, 1, 0.8f));

            var settings = MakeScreen("settingsPanel", menu.transform, Shade);
            var box = Panel(settings.transform, "box", Dark, new Vector2(0.5f, 0.5f), new Vector2(1050, 1050));
            Label(box, "settingsTitle", "Settings", 72, new Vector2(0.5f, 0.88f), new Vector2(900, 120), Color.white, FontStyle.Bold);
            Btn(box, "durationButton", "Session", GreyC, new Vector2(0.5f, 0.68f), new Vector2(860, 140), 46, "durationText");
            Btn(box, "targetButton", "Goal", GreyC, new Vector2(0.5f, 0.52f), new Vector2(860, 140), 46, "targetText");
            Btn(box, "soundButton", "Sound", GreyC, new Vector2(0.5f, 0.36f), new Vector2(860, 140), 46, "soundText");
            Btn(box, "closeSettingsButton", "Done", BlueC, new Vector2(0.5f, 0.14f), new Vector2(600, 140), 50);

            // ---------- Preparation ----------
            var prep = MakeScreen("prepScreen", t, Dark);
            Label(prep, "prepTitle", "Get in position", 76, new Vector2(0.5f, 0.935f), new Vector2(1100, 120), Color.white, FontStyle.Bold);
            Btn(prep, "prepBackButton", "Back", GreyC, new Vector2(0.13f, 0.935f), new Vector2(240, 100), 40);
            var frame = Panel(prep.transform, "prepPreviewFrame", Color.black, new Vector2(0.5f, 0.615f), new Vector2(1000, 1280));
            frame.gameObject.AddComponent<RectMask2D>();
            var prepRaw = RawImg(frame, "prepPreview");
            var prepErr = Label(frame, "prepCameraError", "Starting camera...", 40, new Vector2(0.5f, 0.5f), new Vector2(900, 300), Color.white);
            var dot = Panel(prep.transform, "statusDot", Color.red, new Vector2(0.11f, 0.345f), new Vector2(46, 46));
            dot.GetComponent<Image>().sprite = _knob;
            Label(prep, "statusText", "", 44, new Vector2(0.54f, 0.345f), new Vector2(1000, 80), Color.white, FontStyle.Bold, TextAnchor.MiddleLeft);
            var barBg = Panel(prep.transform, "calibrationBar", new Color(1, 1, 1, 0.15f), new Vector2(0.5f, 0.31f), new Vector2(1000, 22));
            var fill = Panel(barBg, "calibrationFill", GreenC, new Vector2(0.5f, 0.5f), Vector2.zero);
            Stretch(fill.gameObject, barBg);
            var fi = fill.GetComponent<Image>();
            fi.sprite = _round; fi.type = Image.Type.Filled; fi.fillMethod = Image.FillMethod.Horizontal; fi.fillAmount = 0;
            Label(prep, "instructionsText",
                "1.  Lean the phone upright at hip height\n2.  Step back 2-3 m: head to feet in the frame\n3.  Stand still 2 s to calibrate\n4.  Squat to duck, explode up to jump",
                38, new Vector2(0.5f, 0.215f), new Vector2(1100, 280), new Color(1, 1, 1, 0.85f), FontStyle.Normal, TextAnchor.MiddleLeft);
            Btn(prep, "readyButton", "READY", GreenC, new Vector2(0.5f, 0.085f), new Vector2(900, 180), 80);

            // ---------- HUD ----------
            var hud = MakeScreen("hudScreen", t, new Color(0, 0, 0, 0));
            Gradient(hud, true);
            Label(hud, "scoreLabel", "SCORE", 30, new Vector2(0.17f, 0.975f), new Vector2(360, 50), new Color(1, 1, 1, 0.75f), FontStyle.Bold);
            Label(hud, "scoreText", "0", 76, new Vector2(0.17f, 0.945f), new Vector2(360, 100), Color.white, FontStyle.Bold);
            Label(hud, "timeLabel", "TIME", 30, new Vector2(0.5f, 0.975f), new Vector2(360, 50), new Color(1, 1, 1, 0.75f), FontStyle.Bold);
            Label(hud, "timerText", "1:30", 92, new Vector2(0.5f, 0.943f), new Vector2(400, 110), Color.white, FontStyle.Bold);
            Label(hud, "repsLabel", "SQUATS", 30, new Vector2(0.83f, 0.975f), new Vector2(360, 50), new Color(1, 1, 1, 0.75f), FontStyle.Bold);
            Label(hud, "repsText", "0", 76, new Vector2(0.83f, 0.945f), new Vector2(360, 100), Color.white, FontStyle.Bold);
            Btn(hud, "pauseButton", "II", GreyC, new Vector2(0.91f, 0.875f), new Vector2(130, 130), 56);
            Label(hud, "promptText", "", 150, new Vector2(0.5f, 0.74f), new Vector2(1200, 220), OrangeC, FontStyle.Bold);
            Label(hud, "feedbackText", "", 84, new Vector2(0.5f, 0.56f), new Vector2(1200, 140), Color.white, FontStyle.Bold);
            Label(hud, "warningText", "", 42, new Vector2(0.5f, 0.66f), new Vector2(1150, 120), new Color(1f, 0.5f, 0.45f), FontStyle.Bold);
            var hudFrame = Panel(hud.transform, "hudPreviewFrame", Color.black, new Vector2(0.15f, 0.11f), new Vector2(300, 400));
            hudFrame.gameObject.AddComponent<RectMask2D>();
            var hudRaw = RawImg(hudFrame, "hudPreview");

            // ---------- Countdown ----------
            var count = MakeScreen("countdownScreen", t, new Color(0, 0, 0, 0.25f));
            Label(count, "countdownText", "3", 320, new Vector2(0.5f, 0.6f), new Vector2(700, 420), Color.white, FontStyle.Bold);
            Label(count, "countdownHint", "Get ready...", 50, new Vector2(0.5f, 0.5f), new Vector2(900, 90), Color.white);

            // ---------- Pause ----------
            var pause = MakeScreen("pauseScreen", t, Shade);
            Label(pause, "pauseTitle", "Paused", 100, new Vector2(0.5f, 0.64f), new Vector2(900, 160), Color.white, FontStyle.Bold);
            Btn(pause, "resumeButton", "Resume", GreenC, new Vector2(0.5f, 0.5f), new Vector2(800, 170), 64);
            Btn(pause, "quitButton", "Quit to menu", GreyC, new Vector2(0.5f, 0.4f), new Vector2(800, 150), 50);

            // ---------- Results ----------
            var res = MakeScreen("resultsScreen", t, Dark);
            Label(res, "resultTitleText", "Workout complete", 86, new Vector2(0.5f, 0.84f), new Vector2(1150, 140), Color.white, FontStyle.Bold);
            Label(res, "scoreCaption", "SCORE", 40, new Vector2(0.5f, 0.75f), new Vector2(600, 70), new Color(1, 1, 1, 0.7f), FontStyle.Bold);
            Label(res, "finalScoreText", "0", 220, new Vector2(0.5f, 0.68f), new Vector2(900, 260), OrangeC, FontStyle.Bold);
            Label(res, "repsCaption", "JUMPING SQUATS", 34, new Vector2(0.28f, 0.565f), new Vector2(560, 60), new Color(1, 1, 1, 0.7f), FontStyle.Bold);
            Label(res, "resultRepsText", "0", 110, new Vector2(0.28f, 0.52f), new Vector2(560, 140), Color.white, FontStyle.Bold);
            Label(res, "durationCaption", "DURATION", 34, new Vector2(0.72f, 0.565f), new Vector2(560, 60), new Color(1, 1, 1, 0.7f), FontStyle.Bold);
            Label(res, "resultDurationText", "0:00", 110, new Vector2(0.72f, 0.52f), new Vector2(560, 140), Color.white, FontStyle.Bold);
            Label(res, "resultDetailText", "", 38, new Vector2(0.5f, 0.44f), new Vector2(1150, 80), new Color(1, 1, 1, 0.8f));
            Btn(res, "replayButton", "Play again", OrangeC, new Vector2(0.5f, 0.25f), new Vector2(900, 180), 70);
            Btn(res, "resultsMenuButton", "Main menu", GreyC, new Vector2(0.5f, 0.14f), new Vector2(900, 150), 54);

            previews = new Object[] { prepRaw, hudRaw };
            cameraErrors = new Object[] { prepErr };
            return ui;
        }

        static RectTransform Stretch(GameObject go, Transform parent)
        {
            var rt = go.GetComponent<RectTransform>();
            if (rt == null) rt = go.AddComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            return rt;
        }

        static GameObject MakeScreen(string name, Transform parent, Color bg)
        {
            var go = new GameObject(name, typeof(RectTransform));
            Stretch(go, parent);
            var img = go.AddComponent<Image>();
            img.color = bg;
            img.raycastTarget = bg.a > 0.01f;
            return go;
        }

        static void Gradient(GameObject screen, bool top)
        {
            var g = new GameObject(top ? "topShade" : "bottomShade", typeof(RectTransform));
            var rt = g.GetComponent<RectTransform>();
            rt.SetParent(screen.transform, false);
            rt.anchorMin = new Vector2(0, top ? 0.82f : 0f);
            rt.anchorMax = new Vector2(1, top ? 1f : 0.38f);
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            var img = g.AddComponent<Image>();
            img.color = new Color(0, 0, 0, 0.45f);
            img.raycastTarget = false;
        }

        static RectTransform Place(GameObject go, Transform parent, Vector2 anchor, Vector2 size)
        {
            var rt = go.GetComponent<RectTransform>();
            if (rt == null) rt = go.AddComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = anchor;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = size;
            rt.anchoredPosition = Vector2.zero;
            return rt;
        }

        static RectTransform Panel(Transform parent, string name, Color c, Vector2 anchor, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = Place(go, parent, anchor, size);
            var img = go.AddComponent<Image>();
            img.color = c; img.sprite = _round; img.type = Image.Type.Sliced;
            return rt;
        }

        static Text Label(GameObject parent, string name, string text, int size, Vector2 anchor, Vector2 box,
            Color color, FontStyle style = FontStyle.Normal, TextAnchor align = TextAnchor.MiddleCenter)
            => Label(parent.transform, name, text, size, anchor, box, color, style, align);

        static Text Label(Transform parent, string name, string text, int size, Vector2 anchor, Vector2 box,
            Color color, FontStyle style = FontStyle.Normal, TextAnchor align = TextAnchor.MiddleCenter)
        {
            var go = new GameObject(name, typeof(RectTransform));
            Place(go, parent, anchor, box);
            var t = go.AddComponent<Text>();
            t.font = _font; t.text = text; t.fontSize = size; t.color = color; t.fontStyle = style;
            t.alignment = align; t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow; t.raycastTarget = false;
            var sh = go.AddComponent<Shadow>();
            sh.effectColor = new Color(0, 0, 0, 0.6f); sh.effectDistance = new Vector2(3, -3);
            return t;
        }

        static Button Btn(GameObject parent, string name, string text, Color c, Vector2 anchor, Vector2 size,
            int fontSize, string labelName = null)
        {
            var rt = Panel(parent.transform, name, c, anchor, size);
            var b = rt.gameObject.AddComponent<Button>();
            var colors = b.colors;
            colors.highlightedColor = new Color(1, 1, 1, 0.92f);
            colors.pressedColor = new Color(0.8f, 0.8f, 0.8f, 1f);
            colors.disabledColor = new Color(0.5f, 0.5f, 0.5f, 0.5f);
            b.colors = colors;
            var l = Label(rt, labelName ?? name + "Label", text, fontSize, new Vector2(0.5f, 0.5f), Vector2.zero, Color.white, FontStyle.Bold);
            Stretch(l.gameObject, rt);
            return b;
        }

        static Button Btn(RectTransform parent, string name, string text, Color c, Vector2 anchor, Vector2 size,
            int fontSize, string labelName = null) => Btn(parent.gameObject, name, text, c, anchor, size, fontSize, labelName);

        static RawImage RawImg(RectTransform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            Stretch(go, parent);
            var raw = go.AddComponent<RawImage>();
            raw.color = Color.white; raw.raycastTarget = false;
            return raw;
        }
    }
}
#endif
