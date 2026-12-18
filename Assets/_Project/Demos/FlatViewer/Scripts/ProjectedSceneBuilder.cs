using System.Collections.Generic;
using UnityEngine;

namespace CardboardXR.Demos.FlatViewer
{
    /// <summary>
    /// Builds pure-transparent (zero HDRI texture) low-poly geometry placed at the EXACT
    /// (azimuth, elevation, distance) coordinates visually measured from each 4K Poly Haven
    /// panorama so atmospheric mist, depth rim, and live Cinema Hall bounce light align 1:1
    /// with the real visible objects while keeping the outer 4K dome razor-sharp.
    /// </summary>
    public static class ProjectedSceneBuilder
    {
        public static Mesh BuildSmoothGroundedFloor(float radius = 20f, float floorY = -1.65f, int rings = 4, int segs = 48)
        {
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            verts.Add(new Vector3(0f, floorY, 0f));
            norms.Add(Vector3.up);
            uvs.Add(new Vector2(0.5f, 0.5f));

            for (int r = 1; r <= rings; r++)
            {
                float rad = radius * (r / (float)rings);
                for (int s = 0; s <= segs; s++)
                {
                    float az = (s / (float)segs) * Mathf.PI * 2f;
                    float x = Mathf.Sin(az) * rad;
                    float z = Mathf.Cos(az) * rad;
                    verts.Add(new Vector3(x, floorY, z));
                    norms.Add(Vector3.up);
                    uvs.Add(new Vector2(0.5f + x / (radius * 2f), 0.5f + z / (radius * 2f)));
                }
            }

            int stride = segs + 1;
            for (int s = 0; s < segs; s++)
            {
                tris.Add(0); tris.Add(1 + s); tris.Add(1 + s + 1);
            }
            for (int r = 1; r < rings; r++)
            {
                int prevStart = 1 + (r - 1) * stride;
                int curStart = 1 + r * stride;
                for (int s = 0; s < segs; s++)
                {
                    int i0 = prevStart + s;
                    int i1 = i0 + 1;
                    int i2 = curStart + s;
                    int i3 = i2 + 1;
                    tris.Add(i0); tris.Add(i2); tris.Add(i1);
                    tris.Add(i1); tris.Add(i2); tris.Add(i3);
                }
            }

            var mesh = new Mesh { name = "Transparent Grounded Floor" };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        public static Mesh BuildSilhouetteShell(FlatBackground bg)
        {
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            switch (bg)
            {
                case FlatBackground.FilmHall:
                    // Real screen sits at azimuth +92 deg (+X), elevation -3..+18 deg.
                    AddCurvedArcWall(verts, norms, tris, 15f, 165f, -3.5f, -0.3f, 5.2f, 14);   // front seat bowl
                    AddCurvedArcWall(verts, norms, tris, -170f, -15f, -2.1f, 1.3f, 6.4f, 14);  // rear plush seat rows
                    AddArcBox(verts, norms, tris, 92f, 1.4f, 10.2f, 9.2f, 4.1f, 0.4f);         // movie screen plane
                    AddCurvedArcWall(verts, norms, tris, -135f, -55f, 2.2f, 3.6f, 8.2f, 8);    // projector booth windows
                    break;

                case FlatBackground.Rainforest:
                    // Exact visually measured tree trunks (azimuth deg, bottomY, topY, dist, radius)
                    AddTrunk(verts, norms, tris, -40f, -2.2f, 7.5f, 5.5f, 0.44f);
                    AddTrunk(verts, norms, tris, -60f, -2.0f, 8.0f, 7.0f, 0.34f);
                    AddTrunk(verts, norms, tris,  12f, -1.9f, 7.8f, 7.5f, 0.36f);
                    AddTrunk(verts, norms, tris,  56f, -2.2f, 7.2f, 4.8f, 0.38f);
                    AddTrunk(verts, norms, tris,  72f, -2.1f, 7.4f, 6.2f, 0.32f);
                    AddTrunk(verts, norms, tris, 126f, -2.0f, 7.8f, 8.0f, 0.42f);
                    AddTrunk(verts, norms, tris,-150f, -1.9f, 7.6f, 6.5f, 0.40f);
                    // Exact mossy foreground boulders
                    AddArcBox(verts, norms, tris, -18f, -1.55f, 4.5f, 2.4f, 1.45f, 1.8f);
                    AddArcBox(verts, norms, tris,-160f, -1.75f, 4.2f, 2.0f, 1.15f, 1.5f);
                    break;

                case FlatBackground.NightSky:
                    // Exact rocky desert ridge & knolls
                    AddCurvedArcWall(verts, norms, tris,  30f, 145f, -0.5f, 5.8f, 15.0f, 14);  // right mountain ridge
                    AddCurvedArcWall(verts, norms, tris,-140f,-100f, -0.5f, 3.8f, 15.0f, 8);   // left rocky peak
                    AddCurvedArcWall(verts, norms, tris,   5f,  25f, -0.4f, 2.2f, 14.0f, 4);   // center knoll
                    AddArcBox(verts, norms, tris, -58f, -1.45f, 4.5f, 1.7f, 1.0f, 1.4f);       // left foreground bush
                    break;

                case FlatBackground.Sunset:
                    // Exact curved sea-wall railing arc & bollards
                    AddCurvedArcWall(verts, norms, tris, -25f, 135f, -1.55f, -0.75f, 3.0f, 14);
                    AddArcBox(verts, norms, tris, -22f, -1.05f, 2.5f, 0.42f, 1.10f, 0.42f);
                    AddArcBox(verts, norms, tris, 122f, -1.05f, 2.7f, 0.42f, 1.10f, 0.42f);
                    break;

                case FlatBackground.Ocean:
                    // Exact coastal dune headland on the left
                    AddCurvedArcWall(verts, norms, tris, -170f, -45f, -0.5f, 2.4f, 16.0f, 10);
                    break;

                default:
                    return null;
            }

            if (verts.Count == 0)
                return null;

            for (int i = 0; i < verts.Count; i++)
                uvs.Add(new Vector2(0.5f, 0.5f));

            var mesh = new Mesh { name = $"Aligned Objects {bg}" };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        static Vector3 PolarXZ(float azDeg, float dist, float y)
        {
            float rad = azDeg * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(rad) * dist, y, Mathf.Cos(rad) * dist);
        }

        static void AddTrunk(List<Vector3> verts, List<Vector3> norms, List<int> tris,
            float azDeg, float yBot, float yTop, float dist, float radius)
        {
            const int sides = 6;
            Vector3 center = PolarXZ(azDeg, dist, 0f);
            int baseIdx = verts.Count;
            for (int s = 0; s <= sides; s++)
            {
                float a = (s / (float)sides) * Mathf.PI * 2f;
                var n = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                verts.Add(new Vector3(center.x + n.x * radius, yBot, center.z + n.z * radius));
                norms.Add(n);
                verts.Add(new Vector3(center.x + n.x * radius, yTop, center.z + n.z * radius));
                norms.Add(n);
            }
            for (int s = 0; s < sides; s++)
            {
                int i = baseIdx + s * 2;
                tris.Add(i); tris.Add(i + 1); tris.Add(i + 2);
                tris.Add(i + 2); tris.Add(i + 1); tris.Add(i + 3);
            }
        }

        static void AddCurvedArcWall(List<Vector3> verts, List<Vector3> norms, List<int> tris,
            float azStartDeg, float azEndDeg, float yBot, float yTop, float dist, int segs)
        {
            int baseIdx = verts.Count;
            for (int s = 0; s <= segs; s++)
            {
                float az = Mathf.Lerp(azStartDeg, azEndDeg, s / (float)segs);
                Vector3 pBot = PolarXZ(az, dist, yBot);
                Vector3 pTop = PolarXZ(az, dist, yTop);
                Vector3 inward = -PolarXZ(az, 1f, 0f);
                verts.Add(pBot); norms.Add(inward);
                verts.Add(pTop); norms.Add(inward);
            }
            for (int s = 0; s < segs; s++)
            {
                int i = baseIdx + s * 2;
                tris.Add(i); tris.Add(i + 1); tris.Add(i + 2);
                tris.Add(i + 2); tris.Add(i + 1); tris.Add(i + 3);
            }
        }

        static void AddArcBox(List<Vector3> verts, List<Vector3> norms, List<int> tris,
            float azDeg, float centerY, float dist, float width, float height, float depth)
        {
            Quaternion rot = Quaternion.Euler(0f, azDeg, 0f);
            Vector3 c = PolarXZ(azDeg, dist, centerY);
            Vector3 h = new Vector3(width * 0.5f, height * 0.5f, depth * 0.5f);
            Vector3[] p = {
                c + rot * new Vector3(-h.x, -h.y, -h.z),
                c + rot * new Vector3( h.x, -h.y, -h.z),
                c + rot * new Vector3( h.x,  h.y, -h.z),
                c + rot * new Vector3(-h.x,  h.y, -h.z),
                c + rot * new Vector3(-h.x, -h.y,  h.z),
                c + rot * new Vector3( h.x, -h.y,  h.z),
                c + rot * new Vector3( h.x,  h.y,  h.z),
                c + rot * new Vector3(-h.x,  h.y,  h.z),
            };
            AddQuad(verts, norms, tris, p[0], p[1], p[2], p[3], rot * Vector3.back);
            AddQuad(verts, norms, tris, p[5], p[4], p[7], p[6], rot * Vector3.forward);
            AddQuad(verts, norms, tris, p[3], p[2], p[6], p[7], Vector3.up);
            AddQuad(verts, norms, tris, p[4], p[0], p[3], p[7], rot * Vector3.left);
            AddQuad(verts, norms, tris, p[1], p[5], p[6], p[2], rot * Vector3.right);
        }

        static void AddQuad(List<Vector3> verts, List<Vector3> norms, List<int> tris,
            Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n)
        {
            int i = verts.Count;
            verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
            norms.Add(n); norms.Add(n); norms.Add(n); norms.Add(n);
            tris.Add(i); tris.Add(i + 2); tris.Add(i + 1);
            tris.Add(i); tris.Add(i + 3); tris.Add(i + 2);
        }
    }
}
