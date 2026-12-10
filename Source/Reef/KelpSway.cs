using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace Spearfishing;

// Sways the kelp floor in the swell by warping its texture coordinates over the static section mesh; the vertices, and so the
// faded patch edges, stay put. Each kelp section keeps Frames copies of its mesh over one swell, and draws the copy for the
// moment: on 1.7 a material's texture offset changed after its first draw never reached the screen (checked in game,
// 2026-11-18), so nothing is changed once drawn, as the shark keeps one pre-bent mesh per sway frame.
// - The surge runs along the art's current (art/kelp/kelp_art.py, CURRENT -28 degrees in image space), with a quick push and a
//   slow drain rather than an even swing, and a smaller drift across it.
// - It travels: each vertex is a little later in the swell the further it lies along the current, so a swell rolls through
//   the forest instead of the whole floor sliding at once.
// - Deep kelp moves less than shallow.
// - Seagrass reuses the frames at SeagrassAmplitude of kelp's surge and drift.
// Real time, as Waves' sea life and the dive shadows move, frozen while the game is paused.
internal static class KelpSway
{
    // Seagrass sways at half kelp's surge and drift (about 6 px and 2 px of the 512 px texture).
    internal const float SeagrassAmplitude = 0.5f;
    private const int Frames = 40;
    private const float Period = 5f;
    // One texture repeat is 512 px over 8 cells; the surge reaches about 12 px (a fifth of a cell) either way, the drift 4 px.
    private const float TexturePx = 512f, SurgePx = 12f, DriftPx = 4f, DeepScale = 0.45f;
    // Cells from one swell crest to the next along the current, and the spread of the drift across it.
    private const float Wavelength = 14f, CrossWavelength = 23f;
    // CURRENT in UV and map space alike (v and z up, so the image's y flips).
    private static readonly Vector2 Along = new(Mathf.Cos(28f * Mathf.Deg2Rad), Mathf.Sin(28f * Mathf.Deg2Rad));
    private static readonly Vector2 Across = new(-Along.y, Along.x);

    private static float clock;
    private static int lastFrame = -1, lastTick = -1;

    // The frame to draw this frame.
    internal static int Frame { get; private set; }

    // Called once per map per frame (Map.MapUpdate postfix, before the map draws); moves the swell on for the map on screen.
    internal static void MapUpdate(Map map)
    {
        if (lastFrame == Time.frameCount || Find.CurrentMap != map || !WorldRendererUtility.DrawingMap) return;
        lastFrame = Time.frameCount;
        // Ticks run by hand while paused (developer tools, the test runner) count as running.
        int tick = Find.TickManager.TicksGame;
        if (!Find.TickManager.Paused || tick != lastTick) clock = (clock + Mathf.Min(Time.unscaledDeltaTime, 0.1f)) % Period;
        lastTick = tick;
        Frame = Mathf.Min((int)(clock / Period * Frames), Frames - 1);
    }

    // One copy of a finalized kelp submesh per frame of the swell, sharing its vertices, triangles and colours.
    // beyond: the reef beyond the map edge, whose terrain gives the depth of cells past it (null: those cells are skipped).
    // kept: the frames of the layer's last build, taken off the layer by TakeFrames, with the key they were built for. If this
    // build would be the same they are returned as they are (key unchanged); otherwise they are destroyed.
    // amplitude: the share of kelp's surge and drift (seagrass is short and bends at the base, so it moves about half as far).
    internal static Mesh[] BuildFrames(LayerSubMesh subMesh, Map map, Mesh[] kept, ref ulong key, EdgeReefLayout beyond = null, float amplitude = 1f)
    {
        var verts = subMesh.verts;
        var depthScale = new float[verts.Count];
        for (int i = 0; i < verts.Count; i++) depthScale[i] = Mathf.Lerp(1f, DeepScale, DeepShare(map, verts[i], beyond));

        var fingerprint = new Fingerprint();
        fingerprint.Add(verts);
        fingerprint.Add(subMesh.uvs);
        fingerprint.Add(subMesh.colors);
        fingerprint.Add(subMesh.tris);
        fingerprint.Add(depthScale);
        fingerprint.Add(amplitude);
        if (kept != null && fingerprint.Value == key) return kept;
        DestroyFrames(kept);
        key = fingerprint.Value;

        var frames = new Mesh[Frames];
        var uvs = new Vector3[verts.Count];
        for (int f = 0; f < Frames; f++)
        {
            float phase = 2f * Mathf.PI * f / Frames;
            for (int i = 0; i < verts.Count; i++)
            {
                var p = new Vector2(verts[i].x, verts[i].z);
                float along = Vector2.Dot(p, Along) / Wavelength, across = Vector2.Dot(p, Across) / CrossWavelength;
                float surge = Surge(phase - 2f * Mathf.PI * along);
                float drift = Mathf.Sin(phase - 2f * Mathf.PI * (along * 0.5f + across) + 2f);
                Vector2 px = (Along * (surge * SurgePx) + Across * (drift * DriftPx)) * depthScale[i] * amplitude;
                uvs[i] = subMesh.uvs[i] + new Vector3(px.x / TexturePx, px.y / TexturePx, 0f);
            }
            var mesh = new Mesh { name = "KelpSway" }; // not translated
            mesh.SetVertices(verts);
            mesh.SetTriangles(subMesh.tris, 0);
            mesh.SetColors(subMesh.colors);
            mesh.SetUVs(0, new System.Collections.Generic.List<Vector3>(uvs));
            frames[f] = mesh;
        }
        return frames;
    }

    // Animation frames are kept as disabled sub-meshes of their layer, so nothing draws them as static meshes (the layer draws the
    // current frame itself) and whoever frees the layer's sub-meshes frees them too: RimWorld on a map, Endless Horizon on its
    // strips, which never calls Dispose.
    internal static void AttachFrames(SectionLayer layer, Mesh[] frames, Material material)
    {
        foreach (var mesh in frames) layer.subMeshes.Add(new LayerSubMesh(mesh, material) { disabled = true });
    }

    // Takes frames attached earlier off the layer, before it clears or rebuilds its sub-meshes, and leaves them alive.
    internal static void TakeFrames(SectionLayer layer, Mesh[] frames)
    {
        if (frames == null) return;
        layer.subMeshes.RemoveAll(sub => System.Array.IndexOf(frames, sub.mesh) >= 0);
    }

    // Destroying a frame mesh frees its GPU buffers, and RimWorld 1.7's engine (Waylith) compacts the mesh buffer once enough is
    // freed at once: every live mesh then misses a frame, seen as kelp and foam vanishing for one frame some seconds after a
    // regenerate of many layers. Refilling the meshes would not avoid it, since an upload of a changed mesh allocates new buffers
    // and frees the old ones, so layers keep their frames through a rebuild that comes out the same and destroy only the rest.
    internal static void DestroyFrames(Mesh[] frames)
    {
        if (frames == null) return;
        foreach (var mesh in frames) Object.Destroy(mesh);
    }

    // Removes and destroys frames attached earlier.
    internal static void DetachFrames(SectionLayer layer, Mesh[] frames)
    {
        TakeFrames(layer, frames);
        DestroyFrames(frames);
    }

    // A 64-bit hash of the geometry frames are built from, to tell whether a rebuild came out the same.
    internal struct Fingerprint
    {
        private ulong hash;

        public ulong Value => hash;

        public void Add(int value)
        {
            hash = (hash + (uint)value + 0x9E3779B97F4A7C15UL) * 0x100000001B3UL;
            hash ^= hash >> 29;
        }

        public void Add(float value) => Add(System.BitConverter.SingleToInt32Bits(value));

        public void Add(float[] values)
        {
            Add(values.Length);
            foreach (var v in values) Add(v);
        }

        public void Add(System.Collections.Generic.List<float> values)
        {
            Add(values.Count);
            foreach (var v in values) Add(v);
        }

        public void Add(System.Collections.Generic.List<int> values)
        {
            Add(values.Count);
            foreach (var v in values) Add(v);
        }

        public void Add(System.Collections.Generic.List<Vector3> values)
        {
            Add(values.Count);
            foreach (var v in values) { Add(v.x); Add(v.y); Add(v.z); }
        }

        public void Add(System.Collections.Generic.List<Color32> values)
        {
            Add(values.Count);
            foreach (var c in values) Add(c.r | c.g << 8 | c.b << 16 | c.a << 24);
        }
    }

    // A swell's surge: quicker one way than back, from -1 to 1.
    private static float Surge(float a) => (Mathf.Sin(a) + 0.35f * Mathf.Sin(2f * a)) / 1.2f;

    // The share of the four cells around a mesh corner that are deep water.
    private static float DeepShare(Map map, Vector3 corner, EdgeReefLayout beyond)
    {
        int x = Mathf.RoundToInt(corner.x), z = Mathf.RoundToInt(corner.z), deep = 0, any = 0;
        for (int dz = -1; dz <= 0; dz++)
            for (int dx = -1; dx <= 0; dx++)
            {
                var cell = new IntVec3(x + dx, 0, z + dz);
                if (!cell.InBounds(map))
                {
                    var t = beyond?.TerrainAt(cell.x, cell.z) ?? EdgeTerrain.None;
                    if (t == EdgeTerrain.None) continue;
                    any++;
                    if (t == EdgeTerrain.Deep) deep++;
                    continue;
                }
                any++;
                if (map.terrainGrid.TerrainAt(cell) == TerrainDefOf.WaterOceanDeep) deep++;
            }
        return any == 0 ? 0f : (float)deep / any;
    }
}
