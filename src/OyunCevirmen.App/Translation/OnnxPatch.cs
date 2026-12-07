using System.IO;
using System.Text;

namespace OyunCevirmen.App.Translation;

/// <summary>
/// ONNX modeline, dosyayı çözümlemeden düğüm ekler. ONNX dosyası bir protobuf iletisidir ve protobuf'ta aynı ileti
/// alanı iki kez gelirse okuyucu ikisini birleştirir (yinelenen alanlar uç uca eklenir). Bu yüzden dosyanın sonuna
/// yalnızca yeni düğümleri, yeni girdiyi ve çıktıyı taşıyan ikinci bir "graph" alanı eklemek yeterlidir.
/// </summary>
internal static class OnnxPatch
{
    // ModelProto.graph = 7; GraphProto: node = 1, input = 11, output = 12.
    // NodeProto: input = 1, output = 2, name = 3, op_type = 4, attribute = 5.
    // AttributeProto: name = 1, i = 3, type = 20 (INT = 2).
    // ValueInfoProto: name = 1, type = 2; TypeProto.tensor_type = 1; Tensor: elem_type = 1, shape = 2.
    private const int FloatType = 1, Int64Type = 7;

    /// <summary>
    /// logits [parti, konum, sözcük] → <paramref name="position"/> konumu (Gather; yeni bir int64 sayı girdisi) → float (Cast)
    /// → ArgMax → <paramref name="output"/> [parti] (int64). Konum girdi olduğu için çözücü girdisi sabit uzunluğa
    /// dolgulanabilir (nedensel maske sayesinde sonraki dolgu konumları sonucu etkilemez).
    /// </summary>
    public static byte[] NextTokenSuffix(string logits, string output, string position)
    {
        string last = position, lastLogits = output + "_last", asFloat = output + "_f32";
        var graph = new MemoryStream();
        Bytes(graph, 1, Node("Gather", [logits, last], [lastLogits], output + "_gather", ("axis", 1)));
        Bytes(graph, 1, Node("Cast", [lastLogits], [asFloat], output + "_cast", ("to", FloatType)));
        Bytes(graph, 1, Node("ArgMax", [asFloat], [output], output + "_argmax", ("axis", 1), ("keepdims", 0)));
        Bytes(graph, 11, ValueInfo(last, Int64Type, scalar: true));
        Bytes(graph, 12, ValueInfo(output, Int64Type));
        var model = new MemoryStream();
        Bytes(model, 7, graph.ToArray());
        return model.ToArray();
    }

    private static byte[] Node(string op, string[] inputs, string[] outputs, string name, params (string Name, long Value)[] attributes)
    {
        var m = new MemoryStream();
        foreach (var i in inputs) Text(m, 1, i);
        foreach (var o in outputs) Text(m, 2, o);
        Text(m, 3, name);
        Text(m, 4, op);
        foreach (var (n, v) in attributes)
        {
            var a = new MemoryStream();
            Text(a, 1, n);
            VarintField(a, 3, v);
            VarintField(a, 20, 2);
            Bytes(m, 5, a.ToArray());
        }
        return m.ToArray();
    }

    private static byte[] ValueInfo(string name, int elemType, bool scalar = false)
    {
        var tensor = new MemoryStream();
        VarintField(tensor, 1, elemType);
        if (scalar) Bytes(tensor, 2, []); // boş TensorShapeProto = 0 boyutlu (tek sayı)
        var type = new MemoryStream();
        Bytes(type, 1, tensor.ToArray());
        var m = new MemoryStream();
        Text(m, 1, name);
        Bytes(m, 2, type.ToArray());
        return m.ToArray();
    }

    private static void Text(Stream s, int field, string value) => Bytes(s, field, Encoding.UTF8.GetBytes(value));

    private static void Bytes(Stream s, int field, byte[] value)
    {
        Varint(s, (ulong)((field << 3) | 2));
        Varint(s, (ulong)value.Length);
        s.Write(value);
    }

    private static void VarintField(Stream s, int field, long value)
    {
        Varint(s, (ulong)(field << 3));
        Varint(s, unchecked((ulong)value));
    }

    private static void Varint(Stream s, ulong v)
    {
        while (v >= 0x80)
        {
            s.WriteByte((byte)(v | 0x80));
            v >>= 7;
        }
        s.WriteByte((byte)v);
    }
}
