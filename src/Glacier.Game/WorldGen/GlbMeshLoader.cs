namespace Glacier.Game.WorldGen;

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Glacier.Game.Rendering;

/// <summary>
/// Pure C#, zero-dependency, Native-AOT-safe binary glTF 2.0 (.glb) loader.
/// Note: Sculta exports .glb already in right-handed Y-up space, so vertex coordinates
/// are preserved directly without double-swizzling.
/// </summary>
public static class GlbMeshLoader
{
    private const uint GlbMagic = 0x46546C67u; // "glTF"
    private const uint ChunkJson = 0x4E4F534Au; // "JSON"
    private const uint ChunkBin = 0x004E4942u;  // "BIN\0"

    private const int ComponentUnsignedShort = 5123;
    private const int ComponentUnsignedInt = 5125;
    private const int ComponentFloat = 5126;

    public static Mesh3D LoadFromFile(string glbPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(glbPath);
        return LoadFromBytes(File.ReadAllBytes(glbPath));
    }

    public static Mesh3D[] LoadArchetypeKitFromDirectory(string cacheDir, CityBlueprint blueprint)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheDir);
        ArgumentNullException.ThrowIfNull(blueprint);

        var meshes = new Mesh3D[blueprint.Archetypes.Count];
        for (int i = 0; i < blueprint.Archetypes.Count; i++)
        {
            ArchetypeCatalogEntry arch = blueprint.Archetypes[i];
            string path = Path.Combine(cacheDir, arch.GlbFile);
            if (File.Exists(path))
                meshes[i] = LoadFromFile(path);
            else
                meshes[i] = CityGeometryBuilder.CreateBaseAlignedBox(
                    arch.BaseWidthX, arch.BaseHeightZ, arch.BaseDepthY,
                    new Color32(220, 215, 205, 255), arch.SupportsTint ? 1f : 0f);
        }
        return meshes;
    }

    public static Mesh3D[] LoadArchetypeKitFromBundle(string bundlePath, CityBlueprint blueprint)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bundlePath);
        ArgumentNullException.ThrowIfNull(blueprint);

        var meshes = new Mesh3D[blueprint.Archetypes.Count];
        using var zip = ZipFile.OpenRead(bundlePath);
        using var ms = new MemoryStream();

        for (int i = 0; i < blueprint.Archetypes.Count; i++)
        {
            ArchetypeCatalogEntry arch = blueprint.Archetypes[i];
            ZipArchiveEntry? entry = zip.GetEntry($"cache/{arch.GlbFile}");
            if (entry != null)
            {
                ms.SetLength(0);
                using (var s = entry.Open()) s.CopyTo(ms);
                meshes[i] = LoadFromBytes(ms.GetBuffer().AsSpan(0, (int)ms.Length));
            }
            else
            {
                meshes[i] = CityGeometryBuilder.CreateBaseAlignedBox(
                    arch.BaseWidthX, arch.BaseHeightZ, arch.BaseDepthY,
                    new Color32(220, 215, 205, 255), arch.SupportsTint ? 1f : 0f);
            }
        }
        return meshes;
    }

    public static Mesh3D LoadFromBytes(ReadOnlySpan<byte> glb)
    {
        if (glb.Length < 20)
            throw new InvalidDataException("GLB payload is too small.");

        uint magic = MemoryMarshal.Read<uint>(glb);
        if (magic != GlbMagic)
            throw new InvalidDataException($"Invalid GLB magic: 0x{magic:X8}.");

        uint version = MemoryMarshal.Read<uint>(glb.Slice(4));
        if (version != 2)
            throw new InvalidDataException($"Unsupported glTF version: {version}.");

        int offset = 12;
        byte[]? jsonBytes = null;
        int binStart = -1;
        int binLength = 0;

        while (offset + 8 <= glb.Length)
        {
            uint chunkLen = MemoryMarshal.Read<uint>(glb.Slice(offset));
            uint chunkType = MemoryMarshal.Read<uint>(glb.Slice(offset + 4));
            offset += 8;
            if (offset + chunkLen > glb.Length) break;

            if (chunkType == ChunkJson)
            {
                jsonBytes = glb.Slice(offset, (int)chunkLen).ToArray();
            }
            else if (chunkType == ChunkBin)
            {
                binStart = offset;
                binLength = (int)chunkLen;
            }
            offset += (int)chunkLen;
        }

        if (jsonBytes == null || binStart < 0)
            throw new InvalidDataException("GLB is missing JSON or BIN chunk.");

        ReadOnlySpan<byte> bin = glb.Slice(binStart, binLength);
        using var doc = JsonDocument.Parse(jsonBytes);
        JsonElement root = doc.RootElement;

        var bufferViews = root.TryGetProperty("bufferViews", out JsonElement bvs) ? bvs : default;
        var accessors = root.TryGetProperty("accessors", out JsonElement accs) ? accs : default;
        var materials = root.TryGetProperty("materials", out JsonElement mats) ? mats : default;
        var meshes = root.TryGetProperty("meshes", out JsonElement mshs) ? mshs : default;

        if (meshes.ValueKind != JsonValueKind.Array || bufferViews.ValueKind != JsonValueKind.Array || accessors.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("GLB JSON is missing meshes/bufferViews/accessors.");

        // Parse material colors, tint mask, and metallic factor.
        int matCount = materials.ValueKind == JsonValueKind.Array ? materials.GetArrayLength() : 0;
        var matColors = new Color32[matCount];
        var matTint = new float[matCount];
        var matMetallic = new float[matCount];
        for (int i = 0; i < matCount; i++)
        {
            JsonElement mat = materials[i];
            string matName = mat.TryGetProperty("name", out JsonElement nEl) ? (nEl.GetString() ?? "") : "";
            bool isTint = matName.Contains("facade_tint", StringComparison.OrdinalIgnoreCase);
            matTint[i] = isTint ? 1.0f : 0.0f;

            float r = 0.85f, g = 0.85f, b = 0.85f, met = 0.0f;
            if (mat.TryGetProperty("pbrMetallicRoughness", out JsonElement pbr))
            {
                if (pbr.TryGetProperty("baseColorFactor", out JsonElement bcf) && bcf.ValueKind == JsonValueKind.Array && bcf.GetArrayLength() >= 3)
                {
                    r = LinearToSrgb((float)bcf[0].GetDouble());
                    g = LinearToSrgb((float)bcf[1].GetDouble());
                    b = LinearToSrgb((float)bcf[2].GetDouble());
                }
                if (pbr.TryGetProperty("metallicFactor", out JsonElement mf))
                    met = (float)mf.GetDouble();
            }

            matColors[i] = isTint
                ? Color32.White
                : new Color32(ToByte(r), ToByte(g), ToByte(b), 255);
            matMetallic[i] = Math.Clamp(met, 0f, 1f);
        }

        var outVerts = new List<Vertex3D>(1024);
        var outIndices = new List<uint>(2048);

        // Build per-mesh world transform map from scene nodes (usually identity for Sculta exports).
        var meshTransforms = new Dictionary<int, Matrix4x4>();
        if (root.TryGetProperty("nodes", out JsonElement nodes) && nodes.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement node in nodes.EnumerateArray())
            {
                if (!node.TryGetProperty("mesh", out JsonElement mIdxEl)) continue;
                int meshIdx = mIdxEl.GetInt32();
                Matrix4x4 xform = Matrix4x4.Identity;
                if (node.TryGetProperty("matrix", out JsonElement matEl) && matEl.GetArrayLength() == 16)
                {
                    xform = new Matrix4x4(
                        (float)matEl[0].GetDouble(), (float)matEl[1].GetDouble(), (float)matEl[2].GetDouble(), (float)matEl[3].GetDouble(),
                        (float)matEl[4].GetDouble(), (float)matEl[5].GetDouble(), (float)matEl[6].GetDouble(), (float)matEl[7].GetDouble(),
                        (float)matEl[8].GetDouble(), (float)matEl[9].GetDouble(), (float)matEl[10].GetDouble(), (float)matEl[11].GetDouble(),
                        (float)matEl[12].GetDouble(), (float)matEl[13].GetDouble(), (float)matEl[14].GetDouble(), (float)matEl[15].GetDouble());
                }
                else
                {
                    Vector3 t = Vector3.Zero;
                    Quaternion q = Quaternion.Identity;
                    Vector3 s = Vector3.One;
                    if (node.TryGetProperty("translation", out JsonElement trEl) && trEl.GetArrayLength() == 3)
                        t = new Vector3((float)trEl[0].GetDouble(), (float)trEl[1].GetDouble(), (float)trEl[2].GetDouble());
                    if (node.TryGetProperty("rotation", out JsonElement rotEl) && rotEl.GetArrayLength() == 4)
                        q = new Quaternion((float)rotEl[0].GetDouble(), (float)rotEl[1].GetDouble(), (float)rotEl[2].GetDouble(), (float)rotEl[3].GetDouble());
                    if (node.TryGetProperty("scale", out JsonElement scEl) && scEl.GetArrayLength() == 3)
                        s = new Vector3((float)scEl[0].GetDouble(), (float)scEl[1].GetDouble(), (float)scEl[2].GetDouble());
                    xform = Matrix4x4.CreateScale(s) * Matrix4x4.CreateFromQuaternion(q) * Matrix4x4.CreateTranslation(t);
                }
                meshTransforms[meshIdx] = xform;
            }
        }

        int meshCount = meshes.GetArrayLength();
        for (int mi = 0; mi < meshCount; mi++)
        {
            Matrix4x4 xform = meshTransforms.TryGetValue(mi, out Matrix4x4 xf) ? xf : Matrix4x4.Identity;
            JsonElement mesh = meshes[mi];
            if (!mesh.TryGetProperty("primitives", out JsonElement prims) || prims.ValueKind != JsonValueKind.Array)
                continue;

            foreach (JsonElement prim in prims.EnumerateArray())
            {
                if (!prim.TryGetProperty("attributes", out JsonElement attrs) ||
                    !attrs.TryGetProperty("POSITION", out JsonElement posAccEl))
                    continue;

                int posAccIdx = posAccEl.GetInt32();
                int normAccIdx = attrs.TryGetProperty("NORMAL", out JsonElement normAccEl) ? normAccEl.GetInt32() : -1;
                int idxAccIdx = prim.TryGetProperty("indices", out JsonElement idxAccEl) ? idxAccEl.GetInt32() : -1;
                int matIdx = prim.TryGetProperty("material", out JsonElement matIdxEl) ? matIdxEl.GetInt32() : -1;

                Color32 col = (matIdx >= 0 && matIdx < matCount) ? matColors[matIdx] : new Color32(220, 220, 215, 255);
                var uv = (matIdx >= 0 && matIdx < matCount)
                    ? new Vector2(matTint[matIdx], matMetallic[matIdx])
                    : Vector2.Zero;

                Vector3[] positions = ReadVec3Accessor(accessors[posAccIdx], bufferViews, bin);
                Vector3[]? normals = normAccIdx >= 0 ? ReadVec3Accessor(accessors[normAccIdx], bufferViews, bin) : null;
                uint[] indices = idxAccIdx >= 0 ? ReadIndexAccessor(accessors[idxAccIdx], bufferViews, bin) : SequentialIndices(positions.Length);

                if (normals == null)
                {
                    // Compute flat vertex normals when absent.
                    normals = new Vector3[positions.Length];
                    for (int t = 0; t + 2 < indices.Length; t += 3)
                    {
                        uint i0 = indices[t], i1 = indices[t + 1], i2 = indices[t + 2];
                        if (i0 >= positions.Length || i1 >= positions.Length || i2 >= positions.Length) continue;
                        Vector3 n = Vector3.Cross(positions[i1] - positions[i0], positions[i2] - positions[i0]);
                        float len = n.Length();
                        if (len > 1e-6f) n /= len; else n = Vector3.UnitY;
                        normals[i0] += n;
                        normals[i1] += n;
                        normals[i2] += n;
                    }
                    for (int k = 0; k < normals.Length; k++)
                    {
                        float l = normals[k].Length();
                        normals[k] = l > 1e-6f ? normals[k] / l : Vector3.UnitY;
                    }
                }

                uint baseVertex = (uint)outVerts.Count;
                for (int k = 0; k < positions.Length; k++)
                {
                    Vector3 wp = Vector3.Transform(positions[k], xform);
                    Vector3 wn = Vector3.TransformNormal(normals[k], xform);
                    float nl = wn.Length();
                    wn = nl > 1e-6f ? wn / nl : Vector3.UnitY;
                    outVerts.Add(new Vertex3D(wp, wn, uv, col));
                }
                for (int k = 0; k < indices.Length; k++)
                    outIndices.Add(baseVertex + indices[k]);
            }
        }

        if (outVerts.Count == 0 || outIndices.Count == 0)
            throw new InvalidDataException("GLB contained zero drawable triangles.");

        return new Mesh3D(CollectionsMarshal.AsSpan(outVerts), CollectionsMarshal.AsSpan(outIndices));
    }

    private static Vector3[] ReadVec3Accessor(JsonElement acc, JsonElement bufferViews, ReadOnlySpan<byte> bin)
    {
        int bvIdx = acc.GetProperty("bufferView").GetInt32();
        int count = acc.GetProperty("count").GetInt32();
        int accOffset = acc.TryGetProperty("byteOffset", out JsonElement ao) ? ao.GetInt32() : 0;
        JsonElement bv = bufferViews[bvIdx];
        int bvOffset = bv.TryGetProperty("byteOffset", out JsonElement bo) ? bo.GetInt32() : 0;
        int stride = bv.TryGetProperty("byteStride", out JsonElement bs) ? bs.GetInt32() : 12;

        var result = new Vector3[count];
        int start = bvOffset + accOffset;
        for (int i = 0; i < count; i++)
        {
            int o = start + i * stride;
            result[i] = new Vector3(
                MemoryMarshal.Read<float>(bin.Slice(o + 0, 4)),
                MemoryMarshal.Read<float>(bin.Slice(o + 4, 4)),
                MemoryMarshal.Read<float>(bin.Slice(o + 8, 4)));
        }
        return result;
    }

    private static uint[] ReadIndexAccessor(JsonElement acc, JsonElement bufferViews, ReadOnlySpan<byte> bin)
    {
        int bvIdx = acc.GetProperty("bufferView").GetInt32();
        int count = acc.GetProperty("count").GetInt32();
        int compType = acc.GetProperty("componentType").GetInt32();
        int accOffset = acc.TryGetProperty("byteOffset", out JsonElement ao) ? ao.GetInt32() : 0;
        JsonElement bv = bufferViews[bvIdx];
        int bvOffset = bv.TryGetProperty("byteOffset", out JsonElement bo) ? bo.GetInt32() : 0;
        int start = bvOffset + accOffset;

        var result = new uint[count];
        if (compType == ComponentUnsignedShort)
        {
            for (int i = 0; i < count; i++)
                result[i] = MemoryMarshal.Read<ushort>(bin.Slice(start + i * 2, 2));
        }
        else if (compType == ComponentUnsignedInt)
        {
            for (int i = 0; i < count; i++)
                result[i] = MemoryMarshal.Read<uint>(bin.Slice(start + i * 4, 4));
        }
        else if (compType == ComponentFloat)
        {
            throw new InvalidDataException("Float indices are invalid in glTF 2.0.");
        }
        else
        {
            for (int i = 0; i < count; i++)
                result[i] = bin[start + i];
        }
        return result;
    }

    private static uint[] SequentialIndices(int count)
    {
        var idx = new uint[count];
        for (int i = 0; i < count; i++) idx[i] = (uint)i;
        return idx;
    }

    private static float LinearToSrgb(float c) => MathF.Pow(Math.Clamp(c, 0f, 1f), 1f / 2.2f);
    private static byte ToByte(float c) => (byte)Math.Clamp((int)MathF.Round(c * 255f), 0, 255);
}
