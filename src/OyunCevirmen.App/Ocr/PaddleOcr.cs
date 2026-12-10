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
    private int _timedReads; // ilk birkaç okumanın süresi günlüğe yazılır

    /// <summary>Ortalama güveni bunun altında kalan satırlar (gürültü, desen, yarım harf) atılır.</summary>
    public const float MinLineConfidence = 0.55f;
    /// <summary>Tek tanıma çalıştırmasında işlenen en çok satır.</summary>
    private const int RecBatchSize = 6;
    /// <summary>Tanıma modelinin giriş yüksekliği.</summary>
    private const int RecHeight = 48;
    private const int TimedReadCount = 3;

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
            _timedReads = 0;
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
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var boxes = Detect(frame);
        long detMs = sw.ElapsedMilliseconds;
        ct.ThrowIfCancellationRequested();
        var (texts, confidences, runs) = Recognize(frame, boxes, ct);
        long recMs = sw.ElapsedMilliseconds - detMs;

        var lines = new List<OcrLine>();
        int dropped = 0;
        for (int i = 0; i < boxes.Count; i++)
        {
            var text = texts[i].Trim();
            if (text.Length == 0) continue;
            if (confidences[i] < MinLineConfidence) { dropped++; continue; }
            var box = boxes[i];
            lines.Add(new OcrLine(text, new TextBox(
                (double)box.X0 / frame.Width, (double)box.Y0 / frame.Height,
                (double)box.X1 / frame.Width, (double)box.Y1 / frame.Height)));
        }
        if (Interlocked.Increment(ref _timedReads) <= TimedReadCount)
            Services.Log.Info($"PaddleOCR ({(_gpu ? "ekran kartı" : "işlemci")}) {frame.Width}x{frame.Height}: algılama {detMs} ms, " +
                $"tanıma {recMs} ms ({boxes.Count} kutu, {runs} çalıştırma, {dropped} düşük güvenli satır atıldı)");
        return new OcrReading(lines.OrderBy(l => l.Box.Top).ThenBy(l => l.Box.Left).ToList());
    }

    private readonly record struct PixelBox(int X0, int Y0, int X1, int Y1);

    // ---------------- Algılama (DB) ----------------

    /// <summary>
    /// Algılama girişinin boyutu: uzun kenar en çok 960 (kare 1100 pikselden büyükse 1280); küçük kareler
    /// büyütülmez. Boyutlar 32'nin katı.
    /// </summary>
    internal static (int W, int H) DetInputSize(int width, int height)
    {
        int longSide = Math.Max(width, height);
        double maxSide = longSide > 1100 ? 1280 : 960;
        double scale = Math.Min(1.0, maxSide / longSide);
        int w = Math.Max(32, (int)Math.Round(width * scale / 32) * 32);
        int h = Math.Max(32, (int)Math.Round(height * scale / 32) * 32);
        return (w, h);
    }

    private List<PixelBox> Detect(Frame frame)
    {
        var (w, h) = DetInputSize(frame.Width, frame.Height);
        double rx = (double)frame.Width / w, ry = (double)frame.Height / h;

        // Düz dizi (NCHW): her kanal ayrı bir düzlem; DenseTensor dizinleyicisinden çok daha hızlı.
        int plane = w * h;
        var data = new float[3 * plane];
        var px = frame.Pixels;
        int fw = frame.Width;
        var srcX = new int[w];
        for (int x = 0; x < w; x++) srcX[x] = Math.Min(fw - 1, (int)(x * rx)) * 4;
        // (v / 255 - mean) / std  =  v * a + b ; BGR sırası (PaddleOCR gibi)
        const float m0 = 0.485f, m1 = 0.456f, m2 = 0.406f, s0 = 0.229f, s1 = 0.224f, s2 = 0.225f;
        const float a0 = 1f / (255f * s0), a1 = 1f / (255f * s1), a2 = 1f / (255f * s2);
        const float b0 = -m0 / s0, b1 = -m1 / s1, b2 = -m2 / s2;
        Parallel.For(0, h, y =>
        {
            int rowStart = Math.Min(frame.Height - 1, (int)(y * ry)) * fw * 4;
            var c0 = data.AsSpan(y * w, w);
            var c1 = data.AsSpan(plane + y * w, w);
            var c2 = data.AsSpan(2 * plane + y * w, w);
            for (int x = 0; x < w; x++)
            {
                int i = rowStart + srcX[x];
                c0[x] = px[i] * a0 + b0;
                c1[x] = px[i + 1] * a1 + b1;
                c2[x] = px[i + 2] * a2 + b2;
            }
        });
        var input = new DenseTensor<float>(data, new[] { 1, 3, h, w });

        using var results = _det!.Run(new[] { NamedOnnxValue.CreateFromTensor(_det.InputMetadata.Keys.First(), input) });
        var prob = results.First().AsTensor<float>();
        int ph = prob.Dimensions[2], pw = prob.Dimensions[3];
        var map = new float[ph * pw];
        if (prob is DenseTensor<float> dense) dense.Buffer.Span[..map.Length].CopyTo(map);
        else { int k = 0; foreach (var v in prob) { if (k < map.Length) map[k++] = v; } }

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

    /// <summary>Satırın tanıma girişindeki genişliği (yükseklik 48'e ölçeklenince).</summary>
    private static int RecWidth(PixelBox box) =>
        Math.Clamp((int)Math.Ceiling(RecHeight * (double)(box.X1 - box.X0) / (box.Y1 - box.Y0)), 16, 3200);

    /// <summary>
    /// Kutuları toplu olarak tanır: en/boy oranına göre sıralanır, her çalıştırmada en çok <see cref="RecBatchSize"/>
    /// satır, topluluğun en geniş satırına göre sağdan sıfırla (gri) doldurulur. Sonuçlar kutu sırasıyla döner.
    /// </summary>
    private (string[] Texts, float[] Confidences, int Runs) Recognize(Frame frame, List<PixelBox> boxes, CancellationToken ct)
    {
        var texts = new string[boxes.Count];
        var confidences = new float[boxes.Count];
        if (boxes.Count == 0) return (texts, confidences, 0);

        var widths = boxes.Select(RecWidth).ToArray();
        var order = Enumerable.Range(0, boxes.Count).OrderBy(i => widths[i]).ToArray(); // yükseklik sabit: genişlik = oran
        int runs = 0;
        for (int start = 0; start < order.Length; start += RecBatchSize)
        {
            ct.ThrowIfCancellationRequested();
            int n = Math.Min(RecBatchSize, order.Length - start);
            int maxW = 0;
            for (int j = 0; j < n; j++) maxW = Math.Max(maxW, widths[order[start + j]]);

            int imageSize = 3 * RecHeight * maxW;
            var data = new float[n * imageSize]; // 0 = normalleştirilmiş gri; dolgu kendiliğinden hazır
            Parallel.For(0, n, j =>
            {
                int idx = order[start + j];
                FillRecInput(frame, boxes[idx], widths[idx], data.AsSpan(j * imageSize, imageSize), maxW);
            });
            var input = new DenseTensor<float>(data, new[] { n, 3, RecHeight, maxW });

            using var results = _rec!.Run(new[] { NamedOnnxValue.CreateFromTensor(_rec.InputMetadata.Keys.First(), input) });
            runs++;
            var output = results.First().AsTensor<float>();
            int steps = output.Dimensions[1], classes = output.Dimensions[2];
            float[] flat = output is DenseTensor<float> dense ? dense.Buffer.ToArray() : output.ToArray();
            for (int j = 0; j < n; j++)
            {
                int idx = order[start + j];
                (texts[idx], confidences[idx]) = CtcDecode(flat.AsSpan(j * steps * classes, steps * classes), steps, classes);
            }
        }
        return (texts, confidences, runs);
    }

    /// <summary>Kutuyu çift doğrusal ölçekle 48 × w'ye indirip düz NCHW diliminine yazar ((v/255 - 0.5) / 0.5).</summary>
    private static void FillRecInput(Frame frame, PixelBox box, int w, Span<float> dst, int stride)
    {
        int bw = box.X1 - box.X0, bh = box.Y1 - box.Y0;
        var px = frame.Pixels;
        int fw = frame.Width;
        int plane = RecHeight * stride;
        double sx = (double)bw / w, sy = (double)bh / RecHeight;

        // Sütun başına kaynak konumları ve ağırlıklar bir kez hesaplanır.
        Span<int> xa = w <= 1024 ? stackalloc int[w] : new int[w];
        Span<int> xb = w <= 1024 ? stackalloc int[w] : new int[w];
        Span<float> wxs = w <= 1024 ? stackalloc float[w] : new float[w];
        for (int x = 0; x < w; x++)
        {
            double fx = box.X0 + (x + 0.5) * sx - 0.5;
            int x0 = Math.Clamp((int)fx, box.X0, box.X1 - 1), x1 = Math.Min(x0 + 1, box.X1 - 1);
            xa[x] = x0 * 4;
            xb[x] = x1 * 4;
            wxs[x] = (float)Math.Clamp(fx - x0, 0, 1);
        }

        const float scale = 2f / 255f;
        for (int y = 0; y < RecHeight; y++)
        {
            double fy = box.Y0 + (y + 0.5) * sy - 0.5;
            int y0 = Math.Clamp((int)fy, box.Y0, box.Y1 - 1), y1 = Math.Min(y0 + 1, box.Y1 - 1);
            float wy = (float)Math.Clamp(fy - y0, 0, 1);
            int r0 = y0 * fw * 4, r1 = y1 * fw * 4;
            int row = y * stride;
            for (int x = 0; x < w; x++)
            {
                float wx = wxs[x];
                int a = r0 + xa[x], b = r0 + xb[x], c = r1 + xa[x], d = r1 + xb[x];
                for (int ch = 0; ch < 3; ch++)
                {
                    float top = px[a + ch] + (px[b + ch] - px[a + ch]) * wx;
                    float bottom = px[c + ch] + (px[d + ch] - px[c + ch]) * wx;
                    dst[ch * plane + row + x] = (top + (bottom - top) * wy) * scale - 1f;
                }
            }
        }
    }

    /// <summary>CTC açgözlü çözüm: boşluk (0) ve tekrarlar atılır; güven = yazılan karakterlerin ortalama olasılığı.</summary>
    private (string Text, float Confidence) CtcDecode(ReadOnlySpan<float> output, int steps, int classes)
    {
        var sb = new System.Text.StringBuilder();
        int last = 0;
        double sum = 0;
        int count = 0;
        for (int t = 0; t < steps; t++)
        {
            var row = output.Slice(t * classes, classes);
            int best = 0;
            float bestV = float.MinValue;
            for (int c = 0; c < row.Length; c++)
                if (row[c] > bestV) { bestV = row[c]; best = c; }
            if (best != 0 && best != last && best - 1 < _chars.Length)
            {
                sb.Append(_chars[best - 1]);
                sum += bestV;
                count++;
            }
            last = best;
        }
        return (sb.ToString(), count == 0 ? 0f : (float)(sum / count));
    }

    public void Dispose()
    {
        _det?.Dispose();
        _rec?.Dispose();
        _det = null;
        _rec = null;
    }
}
