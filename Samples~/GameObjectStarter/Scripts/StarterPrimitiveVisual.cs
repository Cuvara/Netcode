using UnityEngine;

namespace Samples.GameObjectStarter
{
    /// <summary>
    /// Builds a coloured built-in primitive as a child of this object the first time it wakes.
    /// The sample's prefabs carry this component instead of a mesh, so the prefab files hold no
    /// mesh or material data and a real game replaces it with its own model.
    /// </summary>
    /// <remarks>
    /// The child is built once. A pooled view keeps it across reuse, so a reused view costs no
    /// <c>CreatePrimitive</c> call. The primitive's collider is removed: these views are drawn,
    /// not hit-tested.
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class StarterPrimitiveVisual : MonoBehaviour
    {
        [SerializeField]
        private PrimitiveType shape = PrimitiveType.Capsule;

        [SerializeField]
        private Color color = Color.white;

        [Tooltip("Local position of the primitive. The transform sink puts the pivot 1 unit above the feet, which is the centre of a default capsule.")]
        [SerializeField]
        private Vector3 offset = Vector3.zero;

        [SerializeField]
        private Vector3 scale = Vector3.one;

        private Renderer _renderer;
        private Color _current;

        /// <summary>The colour set in the inspector.</summary>
        public Color BaseColor => color;

        private void Awake() => Build();

        /// <summary>Sets the primitive's colour. Builds the primitive first when it does not exist yet.</summary>
        public void SetColor(Color value)
        {
            Build();
            if (_renderer == null || _current == value)
            {
                return;
            }

            _current = value;
            _renderer.material.color = value;
        }

        private void Build()
        {
            if (_renderer != null)
            {
                return;
            }

            var child = GameObject.CreatePrimitive(shape);
            child.name = "Visual";
            var collider = child.GetComponent<Collider>();
            if (collider != null)
            {
                Destroy(collider);
            }

            var t = child.transform;
            t.SetParent(transform, false);
            t.localPosition = offset;
            t.localRotation = Quaternion.identity;
            t.localScale = scale;

            _renderer = child.GetComponent<Renderer>();
            _current = color;
            _renderer.material.color = color;
        }
    }
}
