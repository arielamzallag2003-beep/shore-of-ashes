using System.Collections.Generic;
using System.Runtime.InteropServices;
using ShoreOfAshes.Core;
using ShoreOfAshes.Utils;
using UnityEngine;
using UnityEngine.Rendering;

namespace ShoreOfAshes.Sim
{
    [StructLayout(LayoutKind.Sequential)]
    public struct SolidData
    {
        public Vector3 Center;
        public float   Radius;
        public float   Strength;

        public const int Stride = GpuResources.SolidStride;
    }

    [DisallowMultipleComponent]
    public sealed class SolidField : MonoBehaviour
    {
        public const int MaxSolids = GpuResources.MaxSolids;

        private const int SlotCooldownFrames = 4;

        private static readonly SolidData ParkedSlot = new SolidData
        {
            Center = new Vector3(-1e6f, -1e6f, -1e6f), Radius = 0f, Strength = 0f,
        };

        [SerializeField] private SandSimulation simulation;

        [Tooltip("Newtons per unit of accumulated push. Tune against body mass.")]
        [SerializeField] private float forceScale = 1.4f;

        [Tooltip("Cells the body must displace before it feels any resistance.")]
        [SerializeField] private int deadZone = 2;

        private static readonly SolidBody[] Slots   = new SolidBody[MaxSolids];
        private static readonly int[]       FreedAt = NeverFreed();
        private static readonly List<SolidBody> Waiting = new List<SolidBody>();

        private readonly SolidData[] upload = new SolidData[MaxSolids];
        private readonly int[] forceReadback = new int[MaxSolids * 4];

        private int  kReset;
        private bool readbackPending;
        private System.Action<AsyncGPUReadbackRequest> onForces;
        private bool readbackFresh;

        public static void Register(SolidBody b)
        {
            if (System.Array.IndexOf(Slots, b) >= 0 || Waiting.Contains(b)) return;
            if (!TryAssignSlot(b)) Waiting.Add(b);
        }

        public static void Unregister(SolidBody b)
        {
            Waiting.Remove(b);
            int slot = System.Array.IndexOf(Slots, b);
            if (slot < 0) return;
            Slots[slot]   = null;
            FreedAt[slot] = Time.frameCount;
        }

        private static int[] NeverFreed()
        {
            var a = new int[MaxSolids];
            for (int i = 0; i < a.Length; i++) a[i] = int.MinValue / 2;
            return a;
        }

        private static bool TryAssignSlot(SolidBody b)
        {
            for (int i = 0; i < MaxSolids; i++)
            {
                if (Slots[i] != null) continue;
                if (Time.frameCount - FreedAt[i] < SlotCooldownFrames) continue;
                Slots[i] = b;
                return true;
            }
            return false;
        }

        public static int SlotOf(SolidBody b) => System.Array.IndexOf(Slots, b);

        public int SlotCount
        {
            get
            {
                for (int i = MaxSolids - 1; i >= 0; i--)
                    if (Slots[i] != null) return i + 1;
                return 0;
            }
        }

        private ComputeBuffer solids => simulation != null && simulation.Resources != null
                                       ? simulation.Resources.Solids : null;

        private void OnEnable()
        {
            if (simulation == null) simulation = FindAnyObjectByType<SandSimulation>();
            if (simulation == null) { enabled = false; return; }

            kReset = simulation.Shader.FindKernel("KResetSolidForces");
            onForces = OnForces;
            simulation.GridCleared += DestroyAllBodies;
        }

        private void OnDisable()
        {
            if (simulation != null) simulation.GridCleared -= DestroyAllBodies;
            if (floorCollider != null) Destroy(floorCollider);
            floorCollider = null;
        }

        private void DestroyAllBodies()
        {
            if (!Application.isPlaying) return;
            for (int i = 0; i < MaxSolids; i++)
                if (Slots[i] != null) Destroy(Slots[i].gameObject);
            foreach (var b in Waiting)
                if (b != null) Destroy(b.gameObject);
            Waiting.Clear();
        }

        public void BindToRenderer(ComputeShader renderShader, int kernel)
        {
            if (solids == null) return;
            renderShader.SetBuffer(kernel, ShaderIDs.Solids, solids);
            renderShader.SetInt(ShaderIDs.SolidCount, SlotCount);
        }

        private GameObject floorCollider;
        private Vector3Int floorGrid;
        private int        floorTop;

        private void EnsureFloor()
        {
            if (simulation.Resources == null) return;

            Vector3Int g   = simulation.Resources.GridSize;
            int        top = simulation.Settings.floorThickness;
            if (floorCollider != null && g == floorGrid && top == floorTop) return;

            if (floorCollider == null)
            {
                floorCollider = new GameObject("SandFloorCollider");
                floorCollider.transform.SetParent(transform, false);
                floorCollider.AddComponent<BoxCollider>();
            }

            floorGrid = g;
            floorTop  = top;
            floorCollider.transform.position = new Vector3(g.x * 0.5f, top - 5f, g.z * 0.5f);
            floorCollider.GetComponent<BoxCollider>().size = new Vector3(g.x, 10f, g.z);
        }

        private void Update()
        {
            if (simulation == null || simulation.Resources == null || solids == null) return;
            EnsureFloor();

            for (int i = 0; i < MaxSolids; i++)
                if (Slots[i] != null && Slots[i].transform.position.y < -64f)
                    Destroy(Slots[i].gameObject);
            for (int i = Waiting.Count - 1; i >= 0; i--)
                if (Waiting[i] == null || Waiting[i].transform.position.y < -64f)
                {
                    if (Waiting[i] != null) Destroy(Waiting[i].gameObject);
                    Waiting.RemoveAt(i);
                }

            while (Waiting.Count > 0 && TryAssignSlot(Waiting[0])) Waiting.RemoveAt(0);

            ApplyReadbackForces();

            int count = SlotCount;
            for (int i = 0; i < count; i++)
            {
                var b = Slots[i];
                upload[i] = b == null ? ParkedSlot : new SolidData
                {
                    Center   = b.transform.position,
                    Radius   = b.Radius,
                    Strength = b.PushStrength,
                };
            }
            solids.SetData(upload, 0, 0, Mathf.Max(count, 1));

            var cs = simulation.Shader;
            cs.SetInt(ShaderIDs.SolidCount, count);

            if (RequestForces())
                cs.Dispatch(kReset, ComputeUtils.Groups(MaxSolids * 4, 64), 1, 1);
        }

        private bool RequestForces()
        {
            var forces = simulation != null && simulation.Resources != null
                       ? simulation.Resources.SolidForces : null;
            if (readbackPending || forces == null) return false;
            readbackPending = true;
            AsyncGPUReadback.Request(forces, onForces);
            return true;
        }

        private void OnForces(AsyncGPUReadbackRequest req)
        {
            readbackPending = false;
            if (req.hasError) return;
            var d = req.GetData<int>();
            int n = Mathf.Min(d.Length, forceReadback.Length);
            for (int i = 0; i < n; i++) forceReadback[i] = d[i];
            readbackFresh = true;
        }

        private void ApplyReadbackForces()
        {
            if (!readbackFresh) return;
            readbackFresh = false;

            const float fixedPoint = 1024f;

            for (int i = 0; i < MaxSolids; i++)
            {
                var b = Slots[i];
                if (b == null || b.Body == null) continue;

                int displaced = forceReadback[i * 4 + 3];
                if (displaced <= deadZone) continue;

                var push = new Vector3(forceReadback[i * 4 + 0],
                                       forceReadback[i * 4 + 1],
                                       forceReadback[i * 4 + 2]) / fixedPoint;

                b.Body.AddForce(-push * forceScale, ForceMode.Force);

                b.Body.AddForce(-b.Body.linearVelocity * displaced * forceScale * 0.02f,
                                ForceMode.Force);
            }
        }
    }
}
