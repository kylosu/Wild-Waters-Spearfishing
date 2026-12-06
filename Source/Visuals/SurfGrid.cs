using System.Collections.Generic;

namespace Spearfishing;

// The grid walk soft surf's four section layers share: a (w x h) lattice of corners laid row by row, w = cells wide + 1, whose
// quads are emitted where something shows. Plain C# with no RimWorld or Unity references, so the unit tests can run it. What
// each layer puts at a corner (altitude, colour, UV, material) stays in the layer.
//
// A struct walker and plain arrays rather than an iterator and delegates: a section rebuild runs this four to ten times per
// section, and each of those would otherwise allocate.
internal static class SurfGrid
{
    // Lower-left corners (i, j) of the quads worth emitting, in loop order (j rows, i along each row). A quad is skipped when
    // all four corner alphas are <= 0. Foam passes its bore strengths as `also`: a corner then counts as the larger of the two.
    // The caller applies its own further skip (cells the field covers or has no row for) to what Next returns.
    internal struct Quads
    {
        private readonly float[] alpha, also;
        private readonly int w, h;
        private int next;

        internal Quads(float[] alpha, float[] also, int w, int h)
        {
            this.alpha = alpha;
            this.also = also;
            this.w = w;
            this.h = h;
            next = 0;
        }

        internal bool Next(out int i, out int j)
        {
            int cols = w - 1, rows = h - 1;
            while (next < cols * rows)
            {
                j = next / cols;
                i = next % cols;
                next++;
                if (Shows(alpha, w, i, j) || also != null && Shows(also, w, i, j)) return true;
            }
            i = j = 0;
            return false;
        }
    }

    // Whether any of the quad's four corners has alpha above 0.
    internal static bool Shows(float[] alpha, int w, int i, int j)
    {
        int at = j * w + i;
        return alpha[at] > 0f || alpha[at + 1] > 0f || alpha[at + w] > 0f || alpha[at + w + 1] > 0f;
    }

    // A weld cache for a lattice: the vertex index each corner was given in the mesh, -1 until it has one.
    internal static int[] NewWeld(int w, int h)
    {
        var index = new int[w * h];
        for (int k = 0; k < index.Length; k++) index[k] = -1;
        return index;
    }

    // The quad's two triangles over its corners a=(i,j), b=(i,j+1), c=(i+1,j+1), d=(i+1,j): (a,b,c) then (a,c,d).
    internal static void Triangles(int a, int b, int c, int d, List<int> tris)
    {
        tris.Add(a); tris.Add(b); tris.Add(c);
        tris.Add(a); tris.Add(c); tris.Add(d);
    }
}
