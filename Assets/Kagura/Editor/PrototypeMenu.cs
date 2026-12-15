using System;
using Kagura.Combat;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Kagura.EditorTools
{
    public static class PrototypeMenu
    {
        const string SceneFolder = "Assets/Kagura/Scenes";
        const string ScenePath = SceneFolder + "/CombatPrototype.unity";

        [MenuItem("Tools/KAGURA/Open Combat Prototype")]
        public static void OpenPrototype() { OpenOrCreate(); }

        [MenuItem("Tools/KAGURA/Play Combat Prototype")]
        public static void PlayPrototype()
        {
            if (OpenOrCreate()) EditorApplication.isPlaying = true;
        }

        static bool OpenOrCreate()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Stop Play Mode before opening the KAGURA prototype scene."); return false;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return false;
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null)
            {
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single); return true;
            }
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
            if (lit == null || unlit == null) { Debug.LogError("URP shaders were not found. Check package import."); return false; }
            if (!AssetDatabase.IsValidFolder(SceneFolder)) AssetDatabase.CreateFolder("Assets/Kagura", "Scenes");
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var entry = new GameObject("KAGURA Combat Prototype");
            entry.AddComponent<KaguraPrototype>().ConfigureShaders(lit, unlit);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, ScenePath)) { Debug.LogError("Could not save isolated prototype scene."); return false; }
            Selection.activeGameObject = entry;
            Debug.Log("KAGURA prototype ready. Press Play or use Tools/KAGURA/Play Combat Prototype. SampleScene was not changed.");
            return true;
        }

        [MenuItem("Tools/KAGURA/Run Combat Logic Self Checks")]
        public static void RunSelfChecks()
        {
            int checks = 0;
            void Check(bool condition, string name)
            {
                if (!condition) throw new InvalidOperationException("KAGURA self-check failed: " + name);
                checks++;
            }
            Check(CombatRules.NextNormal(-1) == 0, "combo initial");
            for (int i = 0; i < CombatRules.NormalCount - 1; i++) Check(CombatRules.NextNormal(i) == i + 1, "combo advances");
            Check(CombatRules.NextNormal(4) == 0, "combo wraps");
            Check(CombatRules.Normal(4).Damage > CombatRules.Normal(0).Damage, "finisher damage");
            Check(CombatRules.Charge(0).Lift > CombatRules.Charge(-1).Lift, "charge launch branch");
            Check(CombatRules.Charge(2).Range > CombatRules.Charge(-1).Range, "charge sweep branch");
            Check(CombatRules.Ultimate.Range > CombatRules.Charge(2).Range, "ultimate range");
            Check(CombatRules.Contains(0, 2, 0, 1, 3, 60), "forward cone");
            Check(!CombatRules.Contains(0, -2, 0, 1, 3, 60), "rear excluded");
            Check(!CombatRules.Contains(0, 4, 0, 1, 3, 180), "distance excluded");
            Check(CombatRules.Contains(0, -2, 0, 1, 3, 180), "circle rear included");
            var attack = new AttackTimeline(); attack.Start(CombatRules.Normal(0));
            Check(!attack.Advance(.02f), "windup"); Check(attack.Advance(.2f), "active hit");
            Check(!attack.Advance(.1f), "no repeat hit"); Check(!attack.Advance(.2f) && !attack.Active, "end recovery");
            attack.Start(CombatRules.Normal(0)); Check(attack.Advance(1f) && !attack.Active, "long frame hit once");
            attack.Start(CombatRules.Normal(0)); attack.Cancel(); Check(!attack.Advance(1f), "cancel clears hit");
            var pause = new HitPauseClock(); pause.Trigger(.09f); pause.Trigger(.03f); pause.Trigger(.09f);
            Check(Mathf.Abs(pause.Remaining - .09f) < .0001f, "pause not additive");
            Check(pause.Consume(.04f) == 0, "pause consumes elapsed");
            Check(Mathf.Abs(pause.Consume(.08f) - .03f) < .0001f, "pause leftover simulation time");
            var grid = new CrowdGrid(24, 2, 1000); grid.Insert(0, 0, 0); grid.Insert(1, 0, 0);
            int c = grid.Cell(0); Check(grid.Head(c, c) == 1 && grid.Next(1) == 0 && grid.Next(0) == -1, "linked cells");
            grid.Clear(); Check(grid.Head(c, c) == -1, "grid reset");
            Check(grid.Cell(-999f) == 0 && grid.Cell(999f) == grid.Width - 1, "grid clamp");
            var meter = new FrameMeter(100); for (int i = 0; i < 99; i++) meter.Add(.01f); meter.Add(.04f);
            meter.Read(out float fps, out float low, out float mean);
            Check(fps > 95 && fps < 98 && Mathf.Abs(low - 25) < .01f && mean > 10f, "rolling frame statistics");
            Debug.Log($"KAGURA combat self-checks: {checks} passed. Scene, C# rendering and performance still require Play Mode validation.");
        }
    }
}
