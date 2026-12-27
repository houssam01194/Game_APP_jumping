using UnityEngine;

namespace JumpingSquat
{
    /// <summary>Keeps a full-screen RectTransform inside the iPhone safe area (Dynamic Island, home bar).</summary>
    [RequireComponent(typeof(RectTransform))]
    public class SafeArea : MonoBehaviour
    {
        Rect _last;

        void Update()
        {
            var sa = UnityEngine.Screen.safeArea;
            if (sa == _last || UnityEngine.Screen.width == 0) return;
            _last = sa;
            var rt = (RectTransform)transform;
            var min = sa.position;
            var max = sa.position + sa.size;
            min.x /= UnityEngine.Screen.width; min.y /= UnityEngine.Screen.height;
            max.x /= UnityEngine.Screen.width; max.y /= UnityEngine.Screen.height;
            rt.anchorMin = min;
            rt.anchorMax = max;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }
    }
}
