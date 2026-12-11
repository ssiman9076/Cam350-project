using System.Diagnostics;
using System.Globalization;
using System.Text;
using Cam.Core;
using Cam.Core.Geometry;
using Cam.Core.Model;
using Cam.Core.Render;
using Cam.Core.Verify;
using Cam.IO.Gerber;
using Clipper2Lib;

namespace Cam.Cli;

/// <summary>
/// 명령줄 도구.
///   cam info &lt;file.gbr&gt;
///   cam roundtrip &lt;in.gbr&gt; [out.gbr] [--compact] [--no-xor] [--unit mm|in]
///   cam svg &lt;in.gbr&gt; &lt;out.svg&gt;
///   cam gen-big &lt;out.gbr&gt; [--count N]
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        Console.OutputEncoding = Encoding.UTF8;
        if (args.Length == 0)
        {
            Console.WriteLine("사용법: cam info|roundtrip|svg|gen-big ...");
            return 2;
        }
        try
        {
            return args[0] switch
            {
                "info" => Info(args[1]),
                "roundtrip" => RoundTrip(args),
                "svg" => Svg(args[1], args[2]),
                "gen-big" => GenBig(args),
                _ => Fail($"알 수 없는 명령 {args[0]}"),
            };
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or FormatException or IndexOutOfRangeException)
        {
            return Fail(ex.Message);
        }
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine("오류: " + message);
        return 1;
    }

    private static int Info(string path)
    {
        var sw = Stopwatch.StartNew();
        Layer layer = GerberReader.ReadFile(path);
        sw.Stop();
        PrintLayer(layer, path, sw.Elapsed);
        return 0;
    }

    private static void PrintLayer(Layer layer, string path, TimeSpan readTime)
    {
        FeatureStore f = layer.Features;
        int[] counts = new int[4];
        for (int i = 0; i < f.Count; i++)
        {
            counts[f.Kind[i]]++;
        }
        Box b = layer.ComputeCenterlineBounds();
        Console.WriteLine($"파일      {path} ({new FileInfo(path).Length:N0} 바이트), 읽기 {readTime.TotalMilliseconds:N0} ms");
        Console.WriteLine($"레이어    {layer.Name} / {layer.Type} / {layer.Side}, 단위 {layer.Unit}, 원본 형식 {layer.SourceFormat.IntegerDigits}.{layer.SourceFormat.DecimalDigits}");
        Console.WriteLine($"도형      {f.Count:N0} (선 {counts[0]:N0}, 원호 {counts[1]:N0}, 플래시 {counts[2]:N0}, 영역 {counts[3]:N0}), 반복 배열 {f.StepRepeats.Count}");
        Console.WriteLine($"애퍼처    {layer.Apertures.Count} (매크로 {layer.Macros.Count}, 블록 {layer.Apertures.Values.Count(a => a.Shape == ApertureShape.Block)})");
        Console.WriteLine($"속성      파일 {layer.FileAttributes.Count}, 속성 묶음 {layer.AttributeSets.Count - 1}");
        if (!b.IsEmpty)
        {
            Console.WriteLine($"범위      {Units.ToMillimeters(b.MinX):0.###},{Units.ToMillimeters(b.MinY):0.###} ~ {Units.ToMillimeters(b.MaxX):0.###},{Units.ToMillimeters(b.MaxY):0.###} mm");
        }
        foreach (string w in layer.Warnings.Take(20))
        {
            Console.WriteLine($"경고      {w}");
        }
        if (layer.Warnings.Count > 20)
        {
            Console.WriteLine($"경고      … 외 {layer.Warnings.Count - 20}건");
        }
    }

    private static int RoundTrip(string[] args)
    {
        string input = args[1];
        string output = args.Length > 2 && !args[2].StartsWith("--", StringComparison.Ordinal) ? args[2] : Path.ChangeExtension(input, ".roundtrip.gbr");
        bool compact = args.Contains("--compact");
        bool xor = !args.Contains("--no-xor");
        LengthUnit? unit = null;
        int ui = Array.IndexOf(args, "--unit");
        if (ui > 0 && ui + 1 < args.Length)
        {
            unit = args[ui + 1] == "in" ? LengthUnit.Inch : LengthUnit.Millimeter;
        }

        var sw = Stopwatch.StartNew();
        Layer a = GerberReader.ReadFile(input);
        TimeSpan tRead = sw.Elapsed;
        PrintLayer(a, input, tRead);

        sw.Restart();
        GerberWriteOptions options = (compact ? GerberWriteOptions.Compact : GerberWriteOptions.Default) with { Unit = unit };
        GerberWriteReport report = GerberWriter.WriteFile(a, output, options);
        TimeSpan tWrite = sw.Elapsed;

        sw.Restart();
        Layer b = GerberReader.ReadFile(output);
        TimeSpan tRead2 = sw.Elapsed;

        long inBytes = new FileInfo(input).Length;
        Console.WriteLine();
        Console.WriteLine($"쓰기      {output}: {report.Bytes:N0} 바이트 ({100.0 * report.Bytes / inBytes:0.0}%), 형식 {report.IntegerDigits}.{report.DecimalDigits} {report.Unit}, 정확 {(report.Exact ? "예" : "아니오")}, {tWrite.TotalMilliseconds:N0} ms");
        foreach (string w in report.Warnings)
        {
            Console.WriteLine($"쓰기 경고 {w}");
        }
        foreach (string w in b.Warnings)
        {
            Console.WriteLine($"다시 읽기 경고 {w}");
        }

        sw.Restart();
        FeatureDiff fd = LayerComparer.Compare(a, b);
        Console.WriteLine($"도형 비교 {(fd.Same ? "같음" : "다름")}: {fd.FeatureCount:N0}개 중 다른 도형 {fd.DifferentFeatures:N0} ({sw.Elapsed.TotalMilliseconds:N0} ms, 다시 읽기 {tRead2.TotalMilliseconds:N0} ms)");
        foreach (string d in fd.Details)
        {
            Console.WriteLine($"  - {d}");
        }

        bool ok = fd.Same;
        if (xor)
        {
            sw.Restart();
            Paths64 imgA = new ImageRenderer(a).Render();
            Paths64 imgB = new ImageRenderer(b).Render();
            GeometryDiff g = ImageCompare.Xor(imgA, imgB);
            Console.WriteLine($"모양 비교 XOR {(g.Same ? "0 (같음)" : $"{g.DiffAreaMm2:0.############} mm² (조각 {g.DiffPieces})")}, 전체 면적 {g.AreaMm2:0.######} mm² ({sw.Elapsed.TotalMilliseconds:N0} ms)");
            ok &= g.Same;
        }
        Console.WriteLine(ok ? "결과      통과" : "결과      실패");
        return ok ? 0 : 3;
    }

    private static int Svg(string input, string output)
    {
        Layer layer = GerberReader.ReadFile(input);
        var renderer = new ImageRenderer(layer);
        Paths64 img = renderer.Render();
        Box b = Box.Empty;
        foreach (Path64 p in img)
        {
            foreach (Point64 q in p)
            {
                b = b.Include(q.X, q.Y);
            }
        }
        b = b.Inflate(Math.Max(b.Width, b.Height) / 40 + 1);
        double s = 1.0 / Units.PerMicrometer; // SVG 1 = 1µm
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"<svg xmlns='http://www.w3.org/2000/svg' viewBox='{b.MinX * s:0.###} {-b.MaxY * s:0.###} {b.Width * s:0.###} {b.Height * s:0.###}' width='1200'>");
        sb.Append("<rect x='-1e9' y='-1e9' width='2e9' height='2e9' fill='#111'/><path fill='#e8b04b' fill-rule='nonzero' d='");
        foreach (Path64 p in img)
        {
            for (int i = 0; i < p.Count; i++)
            {
                sb.Append(i == 0 ? 'M' : 'L').Append(CultureInfo.InvariantCulture, $"{p[i].X * s:0.###} {-p[i].Y * s:0.###}");
            }
            sb.Append('Z');
        }
        sb.Append("'/></svg>");
        File.WriteAllText(output, sb.ToString());
        Console.WriteLine($"{output}: 다각형 {img.Count}개");
        foreach (string w in renderer.Warnings.Concat(layer.Warnings))
        {
            Console.WriteLine($"경고 {w}");
        }
        return 0;
    }

    /// <summary>대용량 시험 레이어: 결정적(항상 같은) 패턴의 선·원호·플래시·영역.</summary>
    private static int GenBig(string[] args)
    {
        string output = args[1];
        int count = 1_000_000;
        int ci = Array.IndexOf(args, "--count");
        if (ci > 0)
        {
            count = int.Parse(args[ci + 1], CultureInfo.InvariantCulture);
        }
        Layer layer = SampleFactory.Big(count);
        var sw = Stopwatch.StartNew();
        GerberWriteReport r = GerberWriter.WriteFile(layer, output, GerberWriteOptions.Default);
        Console.WriteLine($"{output}: 도형 {layer.Features.Count:N0}, {r.Bytes:N0} 바이트, {sw.Elapsed.TotalMilliseconds:N0} ms");
        return 0;
    }
}
