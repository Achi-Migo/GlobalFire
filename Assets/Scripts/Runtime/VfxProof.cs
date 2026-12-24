using System;
using System.Collections;
using System.IO;
using UnityEngine;
using GlobalFire.Presentation;

namespace GlobalFire.Runtime
{
    // Capture-only VFX proof fixtures (tools/art/vfx/vfx_capture.py). Enabled solely by the GFVFXPROOF
    // environment variable together with -gfvisual center; never active in a normal match.
    //   GFVFXPROOF=battle : two small classic armies + defences + pre-damaged buildings fighting at the map centre.
    //   GFVFXPROOF=seq    : deterministic frame sequences (Time.captureFramerate) of a large explosion,
    //                       a building destruction and a tesla strike, written to GFVFXSEQ_DIR.
    public partial class GameBootstrap
    {
        void ConfigureVfxProof()
        {
            string mode = Environment.GetEnvironmentVariable("GFVFXPROOF");
            if (string.IsNullOrEmpty(mode)) return;
            AutoPlay = true; // the centre capture scene is frozen by default; the VFX proof needs live combat
            var proj = CameraProjection.Active;
            Vector2 At(float sx, float sy) => proj.ScreenToGround(new Vector2(sx, sy));
            if (mode == "battle")
            {
                // power for both sides so the tesla coil / prism tower are online
                World.Combat.Spawn("ra2_allied_power_plant", 0, At(-150f, 60f));
                World.Combat.Spawn("ra2_tesla_reactor", 1, At(150f, 60f));
                var hurt = World.Combat.Spawn("ra2_allied_war_factory", 0, At(-110f, -20f));
                hurt.ApplyDamage(hurt.MaxHp * 0.8f);   // critical: fire + thick smoke
                var smoking = World.Combat.Spawn("ra2_soviet_barracks", 1, At(115f, -30f));
                smoking.ApplyDamage(smoking.MaxHp * 0.6f); // yellow: smoke
                World.Combat.Spawn("ra2_prism_tower", 0, At(-62f, 22f));
                World.Combat.Spawn("ra2_tesla_coil", 1, At(62f, 22f));
                for (int i = 0; i < 3; i++)
                {
                    World.Combat.Spawn("ra2_grizzly", 0, At(-40f, -30f + i * 26f));
                    World.Combat.Spawn("ra2_rhino", 1, At(40f, -30f + i * 26f));
                }
                for (int i = 0; i < 4; i++)
                {
                    World.Combat.Spawn("ra2_gi", 0, At(-22f, -50f + i * 12f));
                    World.Combat.Spawn("ra2_conscript", 1, At(22f, -50f + i * 12f));
                }
                World.Combat.Spawn("ra2_flak_trooper", 1, At(30f, -70f));
                World.Combat.Spawn("ra2_ifv", 0, At(-48f, -70f));
            }
            else if (mode == "seq")
            {
                World.Combat.Spawn("ra2_tesla_coil", 0, At(-40f, 10f)); // own side: never hidden by shroud
                gameObject.AddComponent<VfxSequenceCapture>();
            }
        }
    }

    /// <summary>Capture-only: plays preview effects at fixed capture framerate and saves frames.</summary>
    public sealed class VfxSequenceCapture : MonoBehaviour
    {
        IEnumerator Start()
        {
            string dir = Environment.GetEnvironmentVariable("GFVFXSEQ_DIR");
            if (string.IsNullOrEmpty(dir)) yield break;
            Directory.CreateDirectory(dir);
            float t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < 6f) yield return null;
            var fb = FindObjectOfType<BattleFeedback>();
            if (fb == null) { Debug.LogError("VFXSEQ_FAIL no BattleFeedback"); yield break; }
            var proj = CameraProjection.Active;
            Vector2 At(float sx, float sy) => proj.ScreenToGround(new Vector2(sx, sy));
            Time.captureFramerate = 30;
            yield return Sequence(fb, dir, "explosion", At(10f, -20f), At(10f, -20f), 24, 3);
            yield return Wait(60);
            yield return Sequence(fb, dir, "building", At(10f, -20f), At(10f, -20f), 24, 4);
            yield return Wait(90);
            Vector2 coil = At(-40f, 10f);
            foreach (var u in BattleView.Frame.Units)
                if (u.DefId == "ra2_tesla_coil") { coil = u.Position; break; }
            yield return Sequence(fb, dir, "tesla", coil, coil + (At(60f, -30f) - At(0f, 0f)), 16, 1);
            yield return Wait(30);
            yield return Sequence(fb, dir, "dust", At(60f, 20f), At(60f, 20f), 8, 4);
            yield return Wait(30);
            yield return Sequence(fb, dir, "marker", At(-60f, -40f), At(-20f, -60f), 8, 2);
            yield return Wait(30);
            yield return Sequence(fb, dir, "cannon", At(-40f, -30f), At(40f, -30f), 16, 1);
            Time.captureFramerate = 0;
            Debug.Log("VFXSEQ_DONE dir=" + dir);
        }

        static IEnumerator Wait(int frames)
        {
            for (int i = 0; i < frames; i++) yield return null;
        }

        static IEnumerator Sequence(BattleFeedback fb, string dir, string kind, Vector2 at, Vector2 to, int count, int stride)
        {
            yield return new WaitForEndOfFrame();
            fb.PreviewEffect(kind, at, to, 1234);
            for (int i = 0; i < count; i++)
            {
                ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"{kind}_{i:00}.png"));
                for (int k = 0; k < stride; k++) yield return null;
            }
            Debug.Log($"VFXSEQ kind={kind} frames={count} stride={stride}");
        }
    }
}
