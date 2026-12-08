using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace Spearfishing;

// Soft surf's foam: Waves' own lace foam, laid out by Waves' own lace methods on a copy of its
// material, faded by where each spot sits in the wave cycle (SurfArt.FoamCycle): born under each breaking crest, thick right
// behind it, gone within a few cells. Waves' own lace is blanked while soft surf is applied.
//
// On 1.7 a mesh changed after its first draw never reaches the screen (as KelpSway found for its sway), so each section keeps
// FoamFrames fixed copies of its foam mesh, one per step of the wave cycle. Each frame it draws the two copies either side of
// this moment of Waves' scroll, faded into each other by how far the waves have moved between them, so the foam moves on
// smoothly instead of stepping every half cell. The foam texture still drifts by its material's scroll, as Waves' lace does.
//
// The frames are kept as disabled sub-meshes (nothing draws them as static meshes; this layer draws the current ones itself), so
// whoever frees the layer's sub-meshes frees them: RimWorld on a map, Endless Horizon on its strips, which never calls Dispose.
public class SectionLayer_SurfFoam : SectionLayer
{
    // Steps over one full repeat of Waves' wave texture (48 cells): half a cell of the wave train per step.
    private const int FoamFrames = 96;
    // Waves' roller strength from which its foam shows in full.
    private const float RollerForFullFoam = 0.5f;
    // How much of the material's alpha a typical spot of foam keeps after its texture and its fade in the wave cycle: Waves'
    // lace reads about half opaque. The crossfade's weights are evened out for this strength.
    private const float TypicalFoamCoverage = 0.5f;

    private sealed class Part
    {
        public bool Turned;
        public Mesh[] Frames;
    }

    private static int syncFrame = -1, frame, nextFrame;
    // The copies for the step being left and the step being entered: Waves' foam material twice over, faded against each other.
    private static Material leaving, leavingTurned, entering, enteringTurned;
    private readonly List<Part> parts = new();

    // Whether this section has foam to draw (its frames are kept in parts, and as disabled sub-meshes).
    public bool HasMesh => parts.Count > 0;

    public SectionLayer_SurfFoam(Section section) : base(section)
    {
    }

    // Always visible on the map: RimWorld never builds a layer while it reports itself hidden. It builds no mesh while soft surf
    // is not applied, and SoftSurf rebuilds it on every map when that changes. Beyond the edge, see SoftSurfStep.Visible.
    public override bool Visible => base.Visible && SoftSurfStep.Visible(section);

    public override void Regenerate()
    {
        Release();
        if (!SoftSurf.Applied) return;
        SoftSurfStep.Build(this, section, static layer => layer.Build(), "its foam layer threw while building", // not translated
            static layer => layer.Release());
    }

    private void Build()
    {
        if (WavesBridge.FoamMaterial(false) == null) return;
        var field = WavesBridge.SurfFieldFor(Map);
        var roller = WavesBridge.RollerTexture;
        if (field == null || roller == null) return;
        var cycle = SurfArt.FoamCycle(roller);
        var bore = SurfArt.BoreCycle(roller);
        Build(field, cycle, bore, false);
        Build(field, cycle, bore, true);
    }

    private void Build(WavesBridge.SurfField field, float[] cycle, float[] boreCycle, bool turned)
    {
        var rect = section.CellRect;
        int w = rect.Width + 1, h = rect.Height + 1;
        var strength = new float[w * h];
        var boreStrength = new float[w * h];
        bool any = false;
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
            {
                int x = rect.minX + i, z = rect.minZ + j;
                // Foam only where Waves draws a roller to make it: near the shore Waves' rollers fade out, and foam left there
                // read as foam ahead of the next wave's white line.
                float s = WavesBridge.FoamStrength(field, x, z, turned) * Mathf.Clamp01(WavesBridge.RollerStrength(field, x, z, turned) / RollerForFullFoam);
                strength[j * w + i] = s;
                // Near the shore, where Waves' rollers fade out, each wave goes on as a bore of foam to the waterline instead
                // of vanishing.
                float b = WavesBridge.BoreStrength(field, x, z, turned);
                boreStrength[j * w + i] = b;
                any |= s > 0f || b > 0f;
            }
        if (!any) return;

        var verts = new List<Vector3>();
        var uvs = new List<Vector3>();
        var tris = new List<int>();
        var vertStrength = new List<float>();
        var vertBore = new List<float>();
        var wave = new List<float>();
        var index = SurfGrid.NewWeld(w, h);
        float altitude = AltitudeLayer.TerrainScatter.AltitudeFor() + 0.003f;
        int Vertex(int i, int j)
        {
            int at = j * w + i;
            if (index[at] >= 0) return index[at];
            int x = rect.minX + i, z = rect.minZ + j;
            float distance = field.ShoaledDistance(x, z);
            index[at] = verts.Count;
            verts.Add(new Vector3(x, altitude, z));
            uvs.Add(WavesBridge.FoamUv(x, z, distance, turned));
            vertStrength.Add(strength[at]);
            vertBore.Add(boreStrength[at]);
            // Where this corner sits along Waves' wave texture, before the scroll.
            wave.Add(WavesBridge.SurfUv(x, z, distance).y);
            return index[at];
        }
        // A quad shows where the foam or the bore has any strength at one of its corners.
        var quads = new SurfGrid.Quads(strength, boreStrength, w, h);
        while (quads.Next(out int i, out int j))
        {
            if (field.Covered(rect.minX + i, rect.minZ + j) || !field.HasRow(rect.minZ + j)) continue;
            SurfGrid.Triangles(Vertex(i, j), Vertex(i, j + 1), Vertex(i + 1, j + 1), Vertex(i + 1, j), tris);
        }
        if (tris.Count == 0) return;

        var part = new Part { Turned = turned, Frames = new Mesh[FoamFrames] };
        var colors = new List<Color32>(verts.Count);
        for (int f = 0; f < FoamFrames; f++)
        {
            // Frame f is drawn while Waves' scroll sits at v offset f / FoamFrames (mod 1).
            float offset = (float)f / FoamFrames;
            colors.Clear();
            for (int k = 0; k < verts.Count; k++)
            {
                // The cycle is indexed by texture row, which is where Waves' material samples it (v 0 is the first row).
                float t = Mathf.Repeat(wave[k] + offset, 1f);
                int step = Mathf.Clamp((int)(t * SurfArt.FoamCycleSteps), 0, SurfArt.FoamCycleSteps - 1);
                float alpha = Mathf.Max(vertStrength[k] * cycle[step], vertBore[k] * boreCycle[step]);
                colors.Add(new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha) * 255f)));
            }
            var mesh = new Mesh { name = "SoftSurfFoam" }; // not translated
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.SetColors(colors);
            mesh.SetUVs(0, uvs);
            part.Frames[f] = mesh;
        }
        parts.Add(part);
        KelpSway.AttachFrames(this, part.Frames, WavesBridge.FoamMaterial(false));
    }

    // Picks this moment's two steps and their weights, and gives each copy Waves' foam scroll and strength times its weight.
    private static void Crossfade()
    {
        WavesBridge.SyncFoam();
        var foam = WavesBridge.FoamMaterial(false);
        var foamTurned = WavesBridge.FoamMaterial(true);
        leaving ??= new Material(foam);
        leavingTurned ??= new Material(foamTurned);
        entering ??= new Material(foam);
        enteringTurned ??= new Material(foamTurned);
        float at = Mathf.Repeat(WavesBridge.SurfOffset.y, 1f) * FoamFrames;
        frame = Mathf.FloorToInt(at) % FoamFrames;
        nextFrame = (frame + 1) % FoamFrames;
        float t = at - Mathf.Floor(at);
        // Two blended copies at 1 - t and t do not add up: halfway through each step the foam was a tenth fainter, a pulse
        // every 0.6 s that players saw as flicker. As with the dive shadow's blur levels, the leaving copy takes its share and
        // the entering one tops it up to one copy's strength, (1 - leave a)(1 - enter a) = 1 - a, for a typical spot of foam;
        // the two passes square both sides, so that holds for them too.
        float a = Mathf.Clamp01(foam.color.a * TypicalFoamCoverage);
        float leave = 1f - t, enter = t / (1f - a * leave);
        Weigh(leaving, foam, leave);
        Weigh(leavingTurned, foamTurned, leave);
        Weigh(entering, foam, enter);
        Weigh(enteringTurned, foamTurned, enter);
    }

    private static void Weigh(Material copy, Material foam, float weight)
    {
        copy.mainTextureOffset = foam.mainTextureOffset;
        var c = foam.color;
        copy.color = new Color(c.r, c.g, c.b, c.a * weight);
    }

    private void Release()
    {
        foreach (var part in parts) KelpSway.DetachFrames(this, part.Frames);
        parts.Clear();
    }

    public override void DrawLayer()
    {
        if (!SoftSurf.Applied || parts.Count == 0) return;
        SoftSurfStep.Draw(this, section, static layer => layer.Draw(), "its foam layer threw while drawing"); // not translated
    }

    private void Draw()
    {
        if (syncFrame != Time.frameCount)
        {
            syncFrame = Time.frameCount;
            Crossfade();
        }
        // Waves' lace is about half opaque and read white only over its solid veil band; drawn twice it reads white over
        // the soft surf's clearer water too.
        for (int pass = 0; pass < 2; pass++)
            foreach (var part in parts)
            {
                Graphics.DrawMesh(part.Frames[frame], Matrix4x4.identity, part.Turned ? leavingTurned : leaving, 0);
                Graphics.DrawMesh(part.Frames[nextFrame], Matrix4x4.identity, part.Turned ? enteringTurned : entering, 0);
            }
    }
}
