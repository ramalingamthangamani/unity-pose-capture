using UnityEngine;

namespace GraspKit
{
    /// <summary>
    /// The recorder's words, floating in front of the wearer: what it is waiting for, what it
    /// just did, and why it refused.
    ///
    /// <b>Built from nothing but the engine's own text mesh and built-in font</b>, so the kit
    /// brings no UI package, no font asset and no shader of its own into a project — a
    /// recording aid that needed a canvas system set up first would not be drop-on.
    ///
    /// It is authoring scaffolding: plain, legible, and gone the moment recording is switched
    /// off. The buzz and the console line say the same thing, so nothing depends on it being
    /// read.
    /// </summary>
    [AddComponentMenu("")]
    public sealed class GraspRecorderHud : MonoBehaviour
    {
        private const float CharacterSize = 0.0034f;
        private const int FontSize = 64;
        private const float ShadowOffset = 0.0012f;

        private TextMesh _text;
        private TextMesh _shadow;
        private Transform _head;
        private bool _placed;

        /// <summary>Metres in front of the eyes.</summary>
        public float Distance = 0.62f;

        /// <summary>Metres below eye level, so it sits under the hands rather than over them.</summary>
        public float Drop = 0.16f;

        /// <summary>How quickly it follows the head. It trails rather than sticks.</summary>
        public float FollowSpeed = 4f;

        public static GraspRecorderHud Create(Transform parent)
        {
            var root = new GameObject("Grasp Recorder HUD");
            root.transform.SetParent(parent, false);

            var hud = root.AddComponent<GraspRecorderHud>();
            hud._shadow = MakeLine(root.transform, "Shadow", new Color(0f, 0f, 0f, 0.85f),
                                   new Vector3(ShadowOffset, -ShadowOffset, ShadowOffset));
            hud._text = MakeLine(root.transform, "Text", Color.white, Vector3.zero);

            root.SetActive(false);
            return hud;
        }

        private static TextMesh MakeLine(Transform parent, string name, Color colour, Vector3 offset)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = offset;

            var mesh = go.AddComponent<TextMesh>();
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            mesh.font = font;
            mesh.fontSize = FontSize;
            mesh.characterSize = CharacterSize;
            mesh.anchor = TextAnchor.MiddleCenter;
            mesh.alignment = TextAlignment.Center;
            mesh.color = colour;
            mesh.richText = false;

            if (font != null) go.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            return mesh;
        }

        public void Show(string message, Color colour)
        {
            if (_text == null) return;

            _text.text = message;
            _text.color = colour;
            _shadow.text = message;

            if (!gameObject.activeSelf)
            {
                _placed = false;       // arrive in front of the wearer, not where it was last
                gameObject.SetActive(true);
            }
        }

        public void Hide()
        {
            if (gameObject.activeSelf) gameObject.SetActive(false);
        }

        private void LateUpdate()
        {
            if (_head == null)
            {
                Camera cam = Camera.main;
                if (cam == null) return;
                _head = cam.transform;
            }

            Vector3 forward = _head.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 1e-4f) forward = _head.up;   // looking straight down
            forward.y = 0f;
            if (forward.sqrMagnitude < 1e-4f) return;
            forward.Normalize();

            Vector3 target = _head.position + forward * Distance + Vector3.down * Drop;
            Quaternion facing = Quaternion.LookRotation(target - _head.position, Vector3.up);

            if (!_placed)
            {
                transform.SetPositionAndRotation(target, facing);
                _placed = true;
                return;
            }

            float t = 1f - Mathf.Exp(-FollowSpeed * Mathf.Min(Time.unscaledDeltaTime, 0.1f));
            transform.SetPositionAndRotation(Vector3.Lerp(transform.position, target, t),
                                             Quaternion.Slerp(transform.rotation, facing, t));
        }
    }
}
