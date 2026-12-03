using UnityEngine;

namespace ShoreOfAshes.Sim
{
    [RequireComponent(typeof(Rigidbody))]
    public sealed class SolidBody : MonoBehaviour
    {
        [SerializeField] private float radius = 5f;
        [SerializeField] private float pushStrength = 1f;

        public float Radius => radius;
        public float PushStrength => pushStrength;
        public Rigidbody Body { get; private set; }

        private void Awake()
        {
            Body = GetComponent<Rigidbody>();
            var col = GetComponent<SphereCollider>();
            if (col != null) col.radius = radius;
            transform.localScale = Vector3.one;
        }

        private void OnEnable()  => SolidField.Register(this);
        private void OnDisable() => SolidField.Unregister(this);

        public static SolidBody Spawn(Vector3 cellPosition, float radius, float mass)
        {
            var go = new GameObject("Boulder");
            go.transform.position = cellPosition;

            var col = go.AddComponent<SphereCollider>();
            col.radius = radius;

            var rb = go.AddComponent<Rigidbody>();
            rb.mass = mass;
            rb.linearDamping = 0.15f;
            rb.angularDamping = 0.4f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;

            var body = go.AddComponent<SolidBody>();
            body.radius = radius;
            col.radius  = radius;
            return body;
        }
    }
}
