using System.IO;
using UnityEngine;

namespace ChronoWild.Diagnostics
{
    /// <summary>
    /// Records the game to numbered PNG frames at a fixed frame rate (Time.captureFramerate keeps
    /// game time exact however slow writing the frames is), to be joined into a video with ffmpeg:
    ///   ffmpeg -framerate 30 -i frame_%05d.jpg -c:v libx264 -pix_fmt yuv420p Backup.mp4
    /// Start with <see cref="Begin"/> (Play mode or a build).
    /// </summary>
    public sealed class FrameRecorder : MonoBehaviour
    {
        public static FrameRecorder Active { get; private set; }
        public static bool Recording => Active != null;

        string folder;
        int fps, frame, maxFrames;

        public static FrameRecorder Begin(string folder, int fps = 30, float seconds = 150f)
        {
            if (Active != null)
                return Active;
            Directory.CreateDirectory(folder);
            var go = new GameObject("Grabadora de fotogramas");
            DontDestroyOnLoad(go);
            var r = go.AddComponent<FrameRecorder>();
            r.folder = folder;
            r.fps = fps;
            r.maxFrames = Mathf.CeilToInt(seconds * fps);
            Time.captureFramerate = fps;
            Active = r;
            return r;
        }

        public static void End()
        {
            if (Active == null)
                return;
            Time.captureFramerate = 0;
            Debug.Log($"[Grabadora] {Active.frame} fotogramas en {Active.folder}");
            Destroy(Active.gameObject);
            Active = null;
        }

        void Start() => StartCoroutine(Capture());

        // JPEG frames (~0.3 MB at 1080p instead of ~3 MB as PNG), grabbed after the frame is drawn.
        System.Collections.IEnumerator Capture()
        {
            var wait = new WaitForEndOfFrame();
            while (true)
            {
                yield return wait;
                var shot = ScreenCapture.CaptureScreenshotAsTexture();
                File.WriteAllBytes(Path.Combine(folder, $"frame_{frame:00000}.jpg"), shot.EncodeToJPG(92));
                Destroy(shot);
                frame++;
                if (frame >= maxFrames)
                {
                    End();
                    yield break;
                }
            }
        }

        void OnDestroy()
        {
            if (Active == this)
            {
                Time.captureFramerate = 0;
                Active = null;
            }
        }
    }
}
