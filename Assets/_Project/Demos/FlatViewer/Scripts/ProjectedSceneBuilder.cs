using System.Collections.Generic;
using UnityEngine;

namespace CardboardXR.Demos.FlatViewer
{
    /// <summary>
    /// Builds ultra-low-poly 3D proxy meshes matched to each hero HDRI so LiveEnvironmentDome.shader
    /// can project the 4K equirectangular photo onto real 3D stereo depth (zero extra textures,
    /// effortless 60 fps on iPhone 12 Pro A14). Normals point inward toward the viewer so live
    /// movie-screen bounce light illuminates Cinema Hall chairs, walls, and floor naturally.
    /// </summary>
    public static class ProjectedSceneBuilder
    {
        public static Mesh BuildCinemaHallMesh()
        {
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var tris = new List<int>();

            // Sloped cinema auditorium floor (y drops slightly toward front screen at +Z).
            AddQuad(verts, norms, tris,
                new Vector3(-7.5f, -1.75f, -5.5f), new Vector3(7.5f, -1.75f, -5.5f),
                new Vector3(7.5f, -2.15f, 8.5f), new Vector3(-7.5f, -2.15f, 8.5f),
                Vector3.up);

            // Ceiling plane.
            AddQuad(verts, norms, tris,
                new Vector3(-7.5f, 4.8f, 8.5f), new Vector3(7.5f, 4.8f, 8.5f),
                new Vector3(7.5f, 5.2f, -5.5f), new Vector3(-7.5f, 5.2f, -5.5f),
                Vector3.down);

            // Left & right auditorium walls.
            AddQuad(verts, norms, tris,
                new Vector3(-7.5f, -2.15f, 8.5f), new Vector3(-7.5f, -1.75f, -5.5f),
                new Vector3(-7.5f, 5.2f, -5.5f), new Vector3(-7.5f, 4.8f, 8.5f),
                Vector3.right);
            AddQuad(verts, norms, tris,
                new Vector3(7.5f, -1.75f, -5.5f), new Vector3(7.5f, -2.15f, 8.5f),
                new Vector3(7.5f, 4.8f, 8.5f), new Vector3(7.5f, 5.2f, -5.5f),
                Vector3.left);

            // Front screen wall & rear projector wall.
            AddQuad(verts, norms, tris,
                new Vector3(-7.5f, -2.15f, 8.5f), new Vector3(7.5f, -2.15f, 8.5f),
                new Vector3(7.5f, 4.8f, 8.5f), new Vector3(-7.5f, 4.8f, 8.5f),
                Vector3.back);
            AddQuad(verts, norms, tris,
                new Vector3(7.5f, -1.75f, -5.5f), new Vector3(-7.5f, -1.75f, -5.5f),
                new Vector3(-7.5f, 5.2f, -5.5f), new Vector3(7.5f, 5.2f, -5.5f),
                Vector3.forward);

            // Tiered low-poly cinema seat rows flanking a center aisle (real 3D stereo depth + movie bounce light).
            for (int row = 0; row < 5; row++)
            {
                float z = -3.2f + row * 1.9f;
                float floorY = Mathf.Lerp(-1.82f, -2.06f, row / 4f);
                // Skip right in front of the viewer at row 1/2 center aisle.
                for (int side = -1; side <= 1; side += 2)
                {
                    float xCenter = side * 3.8f;
                    // Seat cushion block
                    AddBox(verts, norms, tris, new Vector3(xCenter, floorY + 0.36f, z), new Vector3(5.2f, 0.72f, 0.58f));
                    // Seat backrest block (slightly taller, catches bright movie light from +Z)
                    AddBox(verts, norms, tris, new Vector3(xCenter, floorY + 0.78f, z - 0.24f), new Vector3(5.2f, 0.88f, 0.20f));
                }
            }

            return FinalizeMesh("Projected Cinema Hall", verts, norms, tris);
        }

        public static Mesh BuildRainforestMesh()
        {
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var tris = new List<int>();

            // Grounded forest floor + outer sky/canopy dome.
            AddHemisphereAndFloor(verts, norms, tris, radius: 18f, floorY: -1.65f, rings: 12, segs: 32);

            // 10 low-poly rough tree trunks in an open clearing ring (so rain, fog & light shafts sit in real depth).
            int trunkCount = 10;
            for (int i = 0; i < trunkCount; i++)
            {
                float ang = (i / (float)trunkCount) * Mathf.PI * 2f + 0.24f;
                float dist = (i % 2 == 0) ? 6.8f : 9.4f;
                float r = (i % 3 == 0) ? 0.52f : 0.36f;
                float h = 11.5f;
                Vector3 center = new Vector3(Mathf.Sin(ang) * dist, -1.65f + h * 0.5f, Mathf.Cos(ang) * dist);
                AddCylinder(verts, norms, tris, center, r, h, sides: 6);
            }

            return FinalizeMesh("Projected Rainforest", verts, norms, tris);
        }

        public static Mesh BuildHorizonGroundMesh(string name, float radius = 22f, float floorY = -1.75f)
        {
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var tris = new List<int>();
            AddHemisphereAndFloor(verts, norms, tris, radius, floorY, rings: 14, segs: 40);
            return FinalizeMesh(name, verts, norms, tris);
        }

        static void AddHemisphereAndFloor(List<Vector3> verts, List<Vector3> norms, List<int> tris,
            float radius, float floorY, int rings, int segs)
        {
            // Upper sky dome + slight skirt below horizon.
            int baseIdx = verts.Count;
            float minElev = -0.14f;
            for (int r = 0; r <= rings; r++)
            {
                float t = r / (float)rings;
                float elev = Mathf.Lerp(minElev, Mathf.PI * 0.5f, t);
                float cosE = Mathf.Cos(elev);
                float sinE = Mathf.Sin(elev);
                for (int s = 0; s <= segs; s++)
                {
                    float az = (s / (float)segs) * Mathf.PI * 2f;
                    var n = new Vector3(Mathf.Sin(az) * cosE, sinE, Mathf.Cos(az) * cosE);
                    verts.Add(n * radius);
                    norms.Add(-n);
                }
            }
            int stride = segs + 1;
            for (int r = 0; r < rings; r++)
            {
                for (int s = 0; s < segs; s++)
                {
                    int i0 = baseIdx + r * stride + s;
                    int i1 = i0 + 1;
                    int i2 = i0 + stride;
                    int i3 = i2 + 1;
                    tris.Add(i0); tris.Add(i2); tris.Add(i1);
                    tris.Add(i1); tris.Add(i2); tris.Add(i3);
                }
            }

            // Grounded disk floor extending to the horizon ring.
            int centerIdx = verts.Count;
            verts.Add(new Vector3(0f, floorY, 0f));
            norms.Add(Vector3.up);
            int ringStart = verts.Count;
            for (int s = 0; s <= segs; s++)
            {
                float az = (s / (float)segs) * Mathf.PI * 2f;
                verts.Add(new Vector3(Mathf.Sin(az) * radius, floorY, Mathf.Cos(az) * radius));
                norms.Add(Vector3.up);
            }
            for (int s = 0; s < segs; s++)
            {
                tris.Add(centerIdx);
                tris.Add(ringStart + s);
                tris.Add(ringStart + s + 1);
            }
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

        static void AddBox(List<Vector3> verts, List<Vector3> norms, List<int> tris, Vector3 center, Vector3 size)
        {
            Vector3 h = size * 0.5f;
            Vector3 p000 = center + new Vector3(-h.x, -h.y, -h.z);
            Vector3 p100 = center + new Vector3( h.x, -h.y, -h.z);
            Vector3 p110 = center + new Vector3( h.x,  h.y, -h.z);
            Vector3 p010 = center + new Vector3(-h.x,  h.y, -h.z);
            Vector3 p001 = center + new Vector3(-h.x, -h.y,  h.z);
            Vector3 p101 = center + new Vector3( h.x, -h.y,  h.z);
            Vector3 p111 = center + new Vector3( h.x,  h.y,  h.z);
            Vector3 p011 = center + new Vector3(-h.x,  h.y,  h.z);
            // Front (+Z), Back (-Z), Top (+Y), Left (-X), Right (+X)
            AddQuad(verts, norms, tris, p001, p101, p111, p011, Vector3.forward);
            AddQuad(verts, norms, tris, p100, p000, p010, p110, Vector3.back);
            AddQuad(verts, norms, tris, p010, p110, p111, p011, Vector3.up);
            AddQuad(verts, norms, tris, p000, p001, p011, p010, Vector3.left);
            AddQuad(verts, norms, tris, p101, p100, p110, p111, Vector3.right);
        }

        static void AddCylinder(List<Vector3> verts, List<Vector3> norms, List<int> tris,
            Vector3 center, float radius, float height, int sides)
        {
            float halfH = height * 0.5f;
            int baseIdx = verts.Count;
            for (int s = 0; s <= sides; s++)
            {
                float a = (s / (float)sides) * Mathf.PI * 2f;
                var n = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                verts.Add(center + new Vector3(n.x * radius, -halfH, n.z * radius));
                norms.Add(n);
                verts.Add(center + new Vector3(n.x * radius, halfH, n.z * radius));
                norms.Add(n);
            }
            for (int s = 0; s < sides; s++)
            {
                int i = baseIdx + s * 2;
                tris.Add(i); tris.Add(i + 1); tris.Add(i + 2);
                tris.Add(i + 2); tris.Add(i + 1); tris.Add(i + 3);
            }
        }

        static Mesh FinalizeMesh(string name, List<Vector3> verts, List<Vector3> norms, List<int> tris)
        {
            var mesh = new Mesh { name = name };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
