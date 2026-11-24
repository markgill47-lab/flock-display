using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;

namespace FlockDisplay.EditorTools
{
    /// <summary>Builds Assets/FlockDisplay/Scenes/Flock.unity from code, so the scene setup is reproducible.</summary>
    public static class FlockSceneBuilder
    {
        const string Root = "Assets/FlockDisplay";
        const string ScenePath = Root + "/Scenes/Flock.unity";
        const string ProfilePath = Root + "/Settings/FlockVolumeProfile.asset";

        [MenuItem("Flock Display/Build Scene")]
        public static void Build()
        {
            if (!AssetDatabase.IsValidFolder(Root + "/Scenes")) AssetDatabase.CreateFolder(Root, "Scenes");
            if (!AssetDatabase.IsValidFolder(Root + "/Settings")) AssetDatabase.CreateFolder(Root, "Settings");

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // Camera: solid black, no anti-aliasing (TAA smears small points).
            var cameraGo = new GameObject("Main Camera") { tag = "MainCamera" };
            var camera = cameraGo.AddComponent<Camera>();
            camera.fieldOfView = 40f;
            camera.allowHDR = true;
            cameraGo.transform.position = new Vector3(0f, 0f, -400f);
            var hdCamera = cameraGo.AddComponent<HDAdditionalCameraData>();
            hdCamera.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color;
            hdCamera.backgroundColorHDR = Color.black;
            hdCamera.antialiasing = HDAdditionalCameraData.AntialiasingMode.None;
            hdCamera.dithering = false;

            // Volume: no sky, no fog, fixed exposure, bloom, tonemapping. Everything else off.
            AssetDatabase.DeleteAsset(ProfilePath);
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, ProfilePath);

            var environment = AddOverride<VisualEnvironment>(profile);
            environment.skyType.Override(0);
            environment.skyAmbientMode.Override(SkyAmbientMode.Static);

            AddOverride<Fog>(profile).enabled.Override(false);

            var exposure = AddOverride<Exposure>(profile);
            exposure.mode.Override(ExposureMode.Fixed);
            exposure.fixedExposure.Override(0f);

            var bloom = AddOverride<Bloom>(profile);
            bloom.threshold.Override(1.0f);
            bloom.intensity.Override(0.3f);

            AddOverride<Tonemapping>(profile).mode.Override(TonemappingMode.ACES);
            AddOverride<MotionBlur>(profile).intensity.Override(0f);
            AddOverride<DepthOfField>(profile).focusMode.Override(DepthOfFieldMode.Off);
            AddOverride<FilmGrain>(profile).intensity.Override(0f);
            AddOverride<Vignette>(profile).intensity.Override(0f);

            EditorUtility.SetDirty(profile);

            var volumeGo = new GameObject("Global Volume");
            var volume = volumeGo.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 100f;
            volume.sharedProfile = profile;

            // Custom pass: draw the boids before post-processing.
            var passGo = new GameObject("Boid Draw Pass");
            var passVolume = passGo.AddComponent<CustomPassVolume>();
            passVolume.isGlobal = true;
            passVolume.injectionPoint = CustomPassInjectionPoint.BeforePostProcess;
            var pass = passVolume.AddPassOfType<BoidDrawPass>();
            pass.name = "Boids";
            pass.clearFlags = ClearFlag.None;

            // Controller.
            var flockGo = new GameObject("Flock");
            var flock = flockGo.AddComponent<FlockController>();
            var so = new SerializedObject(flock);
            so.FindProperty("simShader").objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<ComputeShader>(Root + "/Shaders/BoidSim.compute");
            so.FindProperty("pointShader").objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<Shader>(Root + "/Shaders/BoidPoints.shader");
            so.FindProperty("targetCamera").objectReferenceValue = camera;
            so.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.SaveAssets();
            Debug.Log("Flock Display: scene built at " + ScenePath);
        }

        static T AddOverride<T>(VolumeProfile profile) where T : VolumeComponent
        {
            var component = profile.Add<T>(false);
            component.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
            AssetDatabase.AddObjectToAsset(component, profile);
            return component;
        }
    }
}
