using System.IO;
using System.Net.Http;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using OyunCevirmen.App.Capture;
using OyunCevirmen.Core.Settings;
using OyunCevirmen.Core.Text;
using OyunCevirmen.Core.Translation;

namespace OyunCevirmen.App.Ocr;

/// <summary>
/// PaddleOCR (PP-OCRv4 algılama + PP-OCRv3 İngilizce tanıma), ONNX Runtime ile. Ekran kartında DirectML
/// (NVIDIA / AMD / Intel) ile çalışır, yoksa işlemcide. Süslü, renkli ve dış hatlı oyun yazılarında Windows
/// OCR'dan genelde daha iyi okur.
/// </summary>
public sealed class PaddleOcr : IOcrEngine, IDisposable
{
    public const string DetFile = "ch_PP-OCRv4_det_infer.onnx";
    public const string RecFile = "en_PP-OCRv3_rec_infer.onnx";
    private const string BaseUrl = "https://huggingface.co/SWHL/RapidOCR/resolve/main/";
    private static readonly (string File, string Url, long MinSize)[] Files =
    [
        (DetFile, BaseUrl + "PP-OCRv4/" + DetFile, 4_000_000),
        (RecFile, BaseUrl + "PP-OCRv3/" + RecFile, 8_000_000),
    ];

    // Standart en_dict.txt (+ boşluk); modelin içinde "character" bilgisi varsa o kullanılır.
    private const string DefaultChars = "0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~!\"#$%&'()*+,-./ ";

    private InferenceSession? _det;
    private InferenceSession? _rec;
    private string[] _chars = DefaultChars.Select(c => c.ToString()).ToArray();
    private bool _gpu;

    public string Name => _gpu ? "PaddleOCR (ekran kartı)" : "PaddleOCR (işlemci)";
    public bool IsLoaded => _det is not null && _rec is not null;
    public bool UsingGpu => _gpu;

    public static string ModelDirectory => Path.Combine(SettingsStore.DataDirectory, "modeller", "ppocr");

    public static bool ModelsPresent() =>
        Files.All(f => File.Exists(Path.Combine(ModelDirectory, f.File)) && new FileInfo(Path.Combine(ModelDirectory, f.File)).Length >= f.MinSize);

    /// <summary>Modelleri (~15 MB) Hugging Face'ten indirir.</summary>
    public static async Task DownloadAsync(IProgress<string> progress, CancellationToken ct)
    {
        Directory.CreateDirectory(ModelDirectory);
        foreach (var (file, url, minSize) in Files)
        {
            var path = Path.Combine(ModelDirectory, file);
            if (File.Exists(path) && new FileInfo(path).Length >= minSize) continue;
            progress.Report($"İndiriliyor: {file}");
            var bytes = await Http.Client.GetByteArrayAsync(url, ct);
            if (bytes.Length < minSize) throw new InvalidDataException($"{file} eksik indi ({bytes.Length} bayt).");
            await File.WriteAllBytesAsync(path + ".tmp", bytes, ct);
            File.Move(path + ".tmp", path, overwrite: true);
        }
        progress.Report("PaddleOCR modelleri hazır.");
    }

    public bool TryLoad(bool useGpu, out string error)
    {
        error = "";
        if (IsLoaded && _gpu == useGpu) return true;
        Dispose();
        if (!ModelsPresent())
        {
            error = "PaddleOCR modelleri indirilmemiş (Kaynak ve Okuma sekmesi > Modelleri indir).";
            return false;
        }
        try
        {
            _gpu = false;
            if (useGpu)
            {
                try
                {
                    _det = new InferenceSession(Path.Combine(ModelDirectory, DetFile), GpuOptions());
                    _rec = new InferenceSession(Path.Combine(ModelDirectory, RecFile), GpuOptions());
                    _gpu = true;
                }
                catch (Exception e)
                {
                    Services.Log.Error("PaddleOCR DirectML", e);
                    _det?.Dispose();
                    _rec?.Dispose();
                    _det = _rec = null;
                }
            }
            if (!_gpu)
            {
                var cpu = new SessionOptions { GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL, IntraOpNumThreads = Math.Max(2, Environment.ProcessorCount / 2) };
                _det = new InferenceSession(Path.Combine(ModelDirectory, DetFile), cpu);
                _rec = new InferenceSession(Path.Combine(ModelDirectory, RecFile), cpu);
            }
            if (_rec!.ModelMetadata.CustomMetadataMap.TryGetValue("character", out var chars) && chars.Length > 10)
            {
                var list = chars.Split('\n').Select(c => c.TrimEnd('\r')).ToList();
                if (list[^1].Length == 0) list[^1] = " ";
                if (!list.Contains(" ")) list.Add(" ");
                _chars = list.ToArray();
            }
            return true;
        }
        catch (Exception e)
        {
            Dispose();
            error = e.Message;
            return false;
        }
    }

    private static SessionOptions GpuOptions()
    {
        var o = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            EnableMemoryPattern = false,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
        };
        o.AppendExecutionProvider_DML(Native.GpuAdapters.BestIndex()); // işlemci grafiği/sanal ekran değil, asıl kart
        return o;
    }

    public Task<OcrReading> ReadAsync(Frame frame, CancellationToken ct) => Task.Run(() => Read(frame, ct), ct);

    private OcrReading Read(Frame frame, CancellationToken ct)
    {
        if (!IsLoaded) throw new InvalidOperationException("PaddleOCR yüklenmedi.");
        var boxes = Detect(frame);
        var lines = new List<OcrLine>();
        foreach (var box in boxes)
        {
            ct.ThrowIfCancellationRequested();
            var text = Recognize(frame, box);
            if (text.Trim().Length == 0) continue;
            lines.Add(new OcrLine(text.Trim(), new TextBox(
                (double)box.X0 / frame.Width, (double)box.Y0 / frame.Height,
                (double)box.X1 / frame.Width, (double)box.Y1 / frame.Height)));
        }
        return new OcrReading(lines.OrderBy(l => l.Box.Top).ThenBy(l => l.Box.Left).ToList());
    }

    private readonly record struct PixelBox(int X0, int Y0, int X1, int Y1);

    // ---------------- Algılama (DB) ----------------

    private List<PixelBox> Detect(Frame frame)
    {
        // Uzun kenar en çok 1920; boyutlar 32'nin katı.
        double scale = Math.Min(1.0, 1920.0 / Math.Max(frame.Width, frame.Height));
        int w = Math.Max(32, (int)Math.Round(frame.Width * scale / 32) * 32);
        int h = Math.Max(32, (int)Math.Round(frame.Height * scale / 32) * 32);
        double rx = (double)frame.Width / w, ry = (double)frame.Height / h;

        var input = new DenseTensor<float>(new[] { 1, 3, h, w });
        float[] mean = [0.485f, 0.456f, 0.406f], std = [0.229f, 0.224f, 0.225f];
        var px = frame.Pixels;
        Parallel.For(0, h, y =>
        {
            int sy = Math.Min(frame.Height - 1, (int)(y * ry));
            for (int x = 0; x < w; x++)
            {
                int sx = Math.Min(frame.Width - 1, (int)(x * rx));
                int i = (sy * frame.Width + sx) * 4;
                for (int c = 0; c < 3; c++) input[0, c, y, x] = (px[i + c] / 255f - mean[c]) / std[c]; // BGR sırası (PaddleOCR gibi)
            }
        });

        using var results = _det!.Run(new[] { NamedOnnxValue.CreateFromTensor(_det.InputMetadata.Keys.First(), input) });
        var prob = results.First().AsTensor<float>();
        int ph = prob.Dimensions[2], pw = prob.Dimensions[3];
        var map = new float[ph * pw];
        int k = 0;
        foreach (var v in prob) { if (k < map.Length) map[k++] = v; }

        var boxes = new List<PixelBox>();
        var visited = new bool[map.Length];
        var stack = new Stack<int>();
        const float bin = 0.3f, boxThresh = 0.5f, unclip = 1.6f;
        for (int start = 0; start < map.Length; start++)
        {
            if (visited[start] || map[start] <= bin) continue;
            int minX = int.MaxValue, minY = int.MaxValue, maxX = 0, maxY = 0, count = 0;
            double sum = 0;
            stack.Push(start);
            visited[start] = true;
            while (stack.Count > 0)
            {
                int p = stack.Pop();
                int x = p % pw, y = p / pw;
                count++;
                sum += map[p];
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
                if (x > 0) Visit(p - 1);
                if (x < pw - 1) Visit(p + 1);
                if (y > 0) Visit(p - pw);
                if (y < ph - 1) Visit(p + pw);
            }
            void Visit(int q)
            {
                if (!visited[q] && map[q] > bin) { visited[q] = true; stack.Push(q); }
            }

            int bw = maxX - minX + 1, bh = maxY - minY + 1;
            if (bw < 3 || bh < 3 || count < 10) continue;
            if (sum / count < boxThresh) continue;
            // Kutuyu genişlet (DB "unclip"): uzaklık = alan * oran / çevre
            double dist = (double)bw * bh * unclip / (2.0 * (bw + bh));
            int x0 = (int)Math.Max(0, (minX - dist) * frame.Width / (double)pw);
            int y0 = (int)Math.Max(0, (minY - dist) * frame.Height / (double)ph);
            int x1 = (int)Math.Min(frame.Width, (maxX + 1 + dist) * frame.Width / (double)pw);
            int y1 = (int)Math.Min(frame.Height, (maxY + 1 + dist) * frame.Height / (double)ph);
            if (x1 - x0 >= 4 && y1 - y0 >= 4) boxes.Add(new PixelBox(x0, y0, x1, y1));
        }
        return boxes;
    }

    // ---------------- Tanıma (CTC) ----------------

    private string Recognize(Frame frame, PixelBox box)
    {
        const int H = 48;
        int bw = box.X1 - box.X0, bh = box.Y1 - box.Y0;
        int w = Math.Clamp((int)Math.Ceiling(H * (double)bw / bh), 16, 3200);
        var input = new DenseTensor<float>(new[] { 1, 3, H, w });
        var px = frame.Pixels;
        double sx = (double)bw / w, sy = (double)bh / H;
        for (int y = 0; y < H; y++)
        {
            double fy = box.Y0 + (y + 0.5) * sy - 0.5;
            int y0 = Math.Clamp((int)fy, box.Y0, box.Y1 - 1), y1 = Math.Min(y0 + 1, box.Y1 - 1);
            double wy = Math.Clamp(fy - y0, 0, 1);
            for (int x = 0; x < w; x++)
            {
                double fx = box.X0 + (x + 0.5) * sx - 0.5;
                int x0 = Math.Clamp((int)fx, box.X0, box.X1 - 1), x1 = Math.Min(x0 + 1, box.X1 - 1);
                double wx = Math.Clamp(fx - x0, 0, 1);
                int a = (y0 * frame.Width + x0) * 4, b = (y0 * frame.Width + x1) * 4;
                int c = (y1 * frame.Width + x0) * 4, d = (y1 * frame.Width + x1) * 4;
                for (int ch = 0; ch < 3; ch++)
                {
                    double v = (px[a + ch] * (1 - wx) + px[b + ch] * wx) * (1 - wy) + (px[c + ch] * (1 - wx) + px[d + ch] * wx) * wy;
                    input[0, ch, y, x] = (float)((v / 255.0 - 0.5) / 0.5);
                }
            }
        }

        using var results = _rec!.Run(new[] { NamedOnnxValue.CreateFromTensor(_rec.InputMetadata.Keys.First(), input) });
        var output = results.First().AsTensor<float>();
        int steps = output.Dimensions[1], classes = output.Dimensions[2];
        var sb = new System.Text.StringBuilder();
        int last = 0;
        for (int t = 0; t < steps; t++)
        {
            int best = 0;
            float bestV = float.MinValue;
            for (int c = 0; c < classes; c++)
            {
                float v = output[0, t, c];
                if (v > bestV) { bestV = v; best = c; }
            }
            if (best != 0 && best != last && best - 1 < _chars.Length) sb.Append(_chars[best - 1]);
            last = best;
        }
        return sb.ToString();
    }

    public void Dispose()
    {
        _det?.Dispose();
        _rec?.Dispose();
        _det = null;
        _rec = null;
    }
}
