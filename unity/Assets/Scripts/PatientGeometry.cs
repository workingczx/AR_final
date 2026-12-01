using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

public sealed class PatientGeometry
{
    public readonly Mesh Baseline, Modified, Difference;
    public Mesh Envelope { get; private set; }
    public Mesh DenseContext { get; private set; }
    public readonly SurfaceTree[] Walls;

    public PatientGeometry(byte[] bytes)
    {
        using var reader = new BinaryReader(new MemoryStream(bytes));
        if (new string(reader.ReadChars(4)) != "P002")
            throw new InvalidDataException("Expected P002 geometry");
        Baseline = ReadMesh(reader, "Baseline");
        Modified = ReadMesh(reader, "Modified");
        Difference = ReadMesh(reader, "Synthetic difference");
        Walls = new[] { new SurfaceTree(reader), new SurfaceTree(reader) };
        if (reader.BaseStream.Position != reader.BaseStream.Length)
            throw new InvalidDataException("Unexpected patient geometry data");
    }

    public void ApplyVisualAnatomy(byte[] bytes)
    {
        using var reader = new BinaryReader(new MemoryStream(bytes));
        if (new string(reader.ReadChars(4)) != "V4P2") throw new InvalidDataException("Invalid P002 display asset.");
        var originalModified = Modified.vertices;
        ApplyPositions(Baseline,reader);
        ApplyPositions(Modified,reader);
        // Patch triangles were exported from the same vertices as the modified mesh.
        var mapping = new System.Collections.Generic.Dictionary<Vector3,Vector3>(originalModified.Length);
        var smooth = Modified.vertices;
        for (int i = 0; i < smooth.Length; i++) mapping[originalModified[i]] = smooth[i];
        var edge = Difference.vertices;
        for (int i = 0; i < edge.Length; i++) edge[i] = mapping[edge[i]];
        Difference.vertices = edge;
        Difference.RecalculateNormals();
        Envelope = ReadMesh(reader,"Cropped CT tissue envelope");
        DenseContext = ReadMesh(reader,"High-density bone and teeth proxy");
        if (reader.BaseStream.Position != reader.BaseStream.Length)
            throw new InvalidDataException("Unexpected trailing display geometry.");
    }

    static void ApplyPositions(Mesh mesh, BinaryReader reader)
    {
        var positions = mesh.vertices;
        if (reader.ReadInt32() != positions.Length) throw new InvalidDataException("Mismatched P002 display topology.");
        for (int i = 0; i < positions.Length; i++) positions[i] = ReadVector(reader);
        mesh.vertices = positions;
        mesh.RecalculateNormals();
    }

    public static Mesh ReadDisplayMesh(byte[] bytes,string name)
    {
        using var reader = new BinaryReader(new MemoryStream(bytes));
        var mesh = ReadMesh(reader,name);
        if (reader.BaseStream.Position != reader.BaseStream.Length)
            throw new InvalidDataException("Unexpected trailing display mesh data.");
        return mesh;
    }

    public Mesh CreateDifferenceOutline()
    {
        var edges = new System.Collections.Generic.Dictionary<(int,int),int>();
        var triangles = Difference.triangles;
        for (int i=0; i<triangles.Length; i+=3)
        {
            for (int k=0; k<3; k++)
            {
                int a=triangles[i+k], b=triangles[i+(k+1)%3];
                var key = (Mathf.Min(a,b),Mathf.Max(a,b));
                edges.TryGetValue(key,out int count);
                edges[key] = count+1;
            }
        }
        var lines = new System.Collections.Generic.List<int>();
        foreach (var edge in edges)
            if (edge.Value == 1) { lines.Add(edge.Key.Item1); lines.Add(edge.Key.Item2); }
        var mesh = new Mesh { name = "Synthetic patch outline", vertices = Difference.vertices };
        mesh.SetIndices(lines.ToArray(),MeshTopology.Lines,0);
        return mesh;
    }

    static Mesh ReadMesh(BinaryReader reader, string name)
    {
        var vertices = new Vector3[reader.ReadInt32()];
        var indices = new int[reader.ReadInt32()];
        for (int i = 0; i < vertices.Length; i++) vertices[i] = ReadVector(reader);
        for (int i = 0; i < indices.Length; i++) indices[i] = reader.ReadInt32();
        var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
        mesh.vertices = vertices;
        mesh.triangles = indices;
        mesh.RecalculateNormals();
        return mesh;
    }

    static Vector3 ReadVector(BinaryReader r) =>
        new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());

    public sealed class SurfaceTree
    {
        struct Node
        {
            public Vector3 Lower, Upper;
            public int Left, Right, Start, Count;
        }

        readonly Node[] nodes;
        readonly Vector3[] triangleVertices;
        static readonly Vector3[] ClassificationRays = {
            new Vector3(1,.371f,.127f), new Vector3(.193f,1,.419f), new Vector3(.277f,.153f,1)
        };

        public SurfaceTree(BinaryReader reader)
        {
            nodes = new Node[reader.ReadInt32()];
            triangleVertices = new Vector3[3 * reader.ReadInt32()];
            for (int i = 0; i < nodes.Length; i++)
            {
                nodes[i] = new Node {
                    Lower = ReadVector(reader), Upper = ReadVector(reader),
                    Left = reader.ReadInt32(), Right = reader.ReadInt32(),
                    Start = reader.ReadInt32(), Count = reader.ReadInt32()
                };
            }
            for (int i = 0; i < triangleVertices.Length; i++)
                triangleVertices[i] = ReadVector(reader);
        }

        public bool IsClear(Vector3 point, float distance) =>
            !WithinDistance(0, point, distance * distance);

        // Odd/even ray crossings classify arbitrary physical observations. Simulation alone
        // can rely on its continuous sweep from a certified interior seed; tracking cannot.
        public bool ContainsPoint(Vector3 point)
        {
            foreach (Vector3 direction in ClassificationRays)
            {
                int crossings = RayCrossings(0,point,direction);
                if (crossings >= 0) return (crossings & 1) == 1;
            }
            return false; // Ambiguous surface/edge hit: conservatively warn.
        }

        int RayCrossings(int index, Vector3 origin, Vector3 direction)
        {
            Node node = nodes[index];
            float near = 0, far = float.PositiveInfinity;
            for (int axis = 0; axis < 3; axis++)
            {
                float a = (node.Lower[axis]-origin[axis])/direction[axis];
                float b = (node.Upper[axis]-origin[axis])/direction[axis];
                near = Mathf.Max(near,Mathf.Min(a,b));
                far = Mathf.Min(far,Mathf.Max(a,b));
            }
            if (far < near) return 0;
            if (node.Count == 0)
            {
                int left = RayCrossings(node.Left,origin,direction);
                int right = RayCrossings(node.Right,origin,direction);
                return left < 0 || right < 0 ? -1 : left + right;
            }
            int crossings = 0;
            for (int i = 3*node.Start; i < 3*(node.Start+node.Count); i += 3)
            {
                Vector3 a = triangleVertices[i];
                Vector3 edge1 = triangleVertices[i+1]-a, edge2 = triangleVertices[i+2]-a;
                Vector3 p = Vector3.Cross(direction,edge2);
                float determinant = Vector3.Dot(edge1,p);
                if (Mathf.Abs(determinant) < 1e-12f) continue;
                float inverse = 1/determinant;
                Vector3 offset = origin-a;
                float u = Vector3.Dot(offset,p)*inverse;
                Vector3 q = Vector3.Cross(offset,edge1);
                float v = Vector3.Dot(direction,q)*inverse;
                float distance = Vector3.Dot(edge2,q)*inverse;
                const float edgeTolerance = .00001f;
                if (u < -edgeTolerance || v < -edgeTolerance || u+v > 1+edgeTolerance || distance < -1e-7f) continue;
                // Retry another ray rather than double count a shared triangle edge.
                if (u <= edgeTolerance || v <= edgeTolerance || u+v >= 1-edgeTolerance || distance <= 1e-7f) return -1;
                crossings++;
            }
            return crossings;
        }
        bool WithinDistance(int index, Vector3 point, float squaredDistance)
        {
            var node = nodes[index];
            var offset = Vector3.Max(Vector3.zero, Vector3.Max(node.Lower - point, point - node.Upper));
            if (offset.sqrMagnitude > squaredDistance) return false;
            if (node.Count == 0)
                return WithinDistance(node.Left, point, squaredDistance) ||
                       WithinDistance(node.Right, point, squaredDistance);
            for (int i = 3 * node.Start; i < 3 * (node.Start + node.Count); i += 3)
            {
                if (DistanceToTriangle(point, triangleVertices[i], triangleVertices[i + 1],
                        triangleVertices[i + 2]) <= squaredDistance)
                    return true;
            }
            return false;
        }

        static float DistanceToEdge(Vector3 point, Vector3 a, Vector3 b)
        {
            var edge = b - a;
            float t = Mathf.Clamp01(Vector3.Dot(point - a, edge) / edge.sqrMagnitude);
            return (point - a - t * edge).sqrMagnitude;
        }

        static float DistanceToTriangle(Vector3 point, Vector3 a, Vector3 b, Vector3 c)
        {
            var normal = Vector3.Cross(b - a, c - a);
            if (Vector3.Dot(Vector3.Cross(b - a, point - a), normal) >= 0 &&
                Vector3.Dot(Vector3.Cross(c - b, point - b), normal) >= 0 &&
                Vector3.Dot(Vector3.Cross(a - c, point - c), normal) >= 0)
            {
                float projection = Vector3.Dot(point - a, normal);
                return projection * projection / normal.sqrMagnitude;
            }
            return Mathf.Min(DistanceToEdge(point, a, b),
                Mathf.Min(DistanceToEdge(point, b, c), DistanceToEdge(point, c, a)));
        }
    }
}
