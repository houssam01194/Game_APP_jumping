using UnityEngine;
using UnityEngine.UI;

namespace JumpingSquat
{
    /// <summary>
    /// Shows the live camera image (provided by PoseDetectionManager) in one or more RawImages,
    /// correctly rotated, mirrored (selfie view) and aspect-fitted inside their parent rect.
    /// Camera permission itself is requested by PoseDetectionManager when it starts.
    /// </summary>
    public class CameraManager : MonoBehaviour
    {
        [SerializeField] RawImage[] previews;
        [SerializeField] Text[] errorLabels;

        void LateUpdate()
        {
            var pd = PoseDetectionManager.Instance;
            if (pd == null) return;

            foreach (var l in errorLabels)
                if (l != null) l.text = pd.CameraError ?? (pd.CameraRunning ? "" : "Starting camera...");

            if (!pd.CameraRunning || pd.CameraTexture == null) return;
            var tex = pd.CameraTexture;
            if (tex.width <= 16) return; // WebCamTexture not ready yet

            foreach (var raw in previews)
            {
                if (raw == null) continue;
                if (raw.texture != tex) raw.texture = tex;
                Fit(raw, tex, pd.CameraRotation, pd.CameraFrontFacing, pd.CameraVerticallyFlipped);
            }
        }

        static void Fit(RawImage raw, Texture tex, int rotation, bool mirror, bool vFlip)
        {
            var rt = raw.rectTransform;
            var parent = rt.parent as RectTransform;
            if (parent == null) return;

            bool sideways = rotation == 90 || rotation == 270;
            float w = sideways ? tex.height : tex.width;   // size after rotation
            float h = sideways ? tex.width : tex.height;
            Vector2 box = parent.rect.size;
            float scale = Mathf.Max(box.x / w, box.y / h);  // fill (crop) the box

            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(tex.width, tex.height) * scale;
            rt.localEulerAngles = new Vector3(0, 0, -rotation);

            // mirror like a selfie, compensate a vertically mirrored camera buffer
            var uv = new Rect(0, 0, 1, 1);
            bool flipX = mirror, flipY = vFlip;
            if (sideways) { bool t = flipX; flipX = flipY; flipY = t; }
            if (flipX) { uv.x = 1; uv.width = -1; }
            if (flipY) { uv.y = 1; uv.height = -1; }
            raw.uvRect = uv;
        }
    }
}
