using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Cam.Core;
using Cam.Core.Model;

namespace Cam.IO.Gerber;

/// <summary>쓰기 설정.</summary>
public sealed record GerberWriteOptions
{
    /// <summary>쓸 단위. 없으면 원본 단위.</summary>
    public LengthUnit? Unit { get; init; }

    /// <summary>
    /// 최소 소수 자리. 기본은 호환을 위해 mm 5, inch 6(거버 규격 권장).
    /// 0으로 두면 정확히 표현되는 가장 적은 자리만 쓴다(용량 최소).
    /// </summary>
    public int? MinimumDecimals { get; init; }

    /// <summary>머리말 주석(G04). null이면 쓰지 않는다.</summary>
    public string? Comment { get; init; } = "CamEngine";

    public static readonly GerberWriteOptions Default = new();

    /// <summary>용량 최소: 필요한 소수 자리만, 주석 없음.</summary>
    public static readonly GerberWriteOptions Compact = new() { MinimumDecimals = 0, Comment = null };
}

/// <summary>쓰기 결과: 좌표 형식, 정확했는지(반올림 없음), 바이트 수.</summary>
public sealed record GerberWriteReport(LengthUnit Unit, int IntegerDigits, int DecimalDigits, bool Exact, long Bytes, IReadOnlyList<string> Warnings);

/// <summary>
/// 거버 RS-274X 쓰기. 원호는 G02/G03 그대로, 좌표는 모달(바뀐 축만), 앞자리 0 생략, 필요한 소수 자리만 쓴다.
/// D코드 번호·매크로·블록·반복 배열·X2 속성·애퍼처 변환을 그대로 보존해 다시 읽으면 도형이 같다.
/// </summary>
public sealed class GerberWriter
{
    private readonly Layer _layer;
    private readonly GerberWriteOptions _options;
    private readonly StreamWriterAscii _w;
    private readonly List<string> _warnings = [];
    private LengthUnit _unit;
    private int _dec;
    private int _int;
    private long _factor;
    private bool _exact = true;

    // 상태
    private long _x = long.MinValue;
    private long _y = long.MinValue;
    private int _aperture = -1;
    private int _interp = -1; // 1, 2, 3
    private Polarity _polarity = Polarity.Dark;
    private Xform _xform = Xform.Identity;
    private AttributeSet _attrs = AttributeSet.Empty;

    private GerberWriter(Layer layer, Stream stream, GerberWriteOptions options)
    {
        _layer = layer;
        _options = options;
        _w = new StreamWriterAscii(stream);
    }

    public static GerberWriteReport WriteFile(Layer layer, string path, GerberWriteOptions? options = null)
    {
        using FileStream fs = File.Create(path);
        return Write(layer, fs, options);
    }

    public static string WriteString(Layer layer, GerberWriteOptions? options = null)
    {
        using var ms = new MemoryStream();
        Write(layer, ms, options);
        return Encoding.ASCII.GetString(ms.ToArray());
    }

    public static GerberWriteReport Write(Layer layer, Stream stream, GerberWriteOptions? options = null)
    {
        var w = new GerberWriter(layer, stream, options ?? GerberWriteOptions.Default);
        w.Run();
        w._w.Flush();
        return new GerberWriteReport(w._unit, w._int, w._dec, w._exact, w._w.Written, w._warnings);
    }

    private void Run()
    {
        _unit = _options.Unit ?? _layer.Unit;
        ChooseFormat();

        if (_options.Comment is { } comment)
        {
            Line($"G04 {Sanitize(comment)}*");
        }
        Line($"%FSLAX{_int}{_dec}Y{_int}{_dec}*%");
        Line(_unit == LengthUnit.Millimeter ? "%MOMM*%" : "%MOIN*%");
        foreach (KeyValuePair<string, string[]> fa in _layer.FileAttributes)
        {
            Line($"%TF{Attr(fa.Key, fa.Value)}*%");
        }
        foreach (string name in _layer.MacroOrder)
        {
            ApertureMacro m = _layer.Macros[name];
            _w.Write("%AM").Write(m.Name).Write("*\n");
            foreach (string st in m.BodyText)
            {
                _w.Write(st).Write("*\n");
            }
            Line("%");
        }

        // 표준·매크로 애퍼처 먼저(번호순), 블록은 의존 순서대로.
        var apAttrs = AttributeSet.Empty;
        foreach (Aperture ap in _layer.Apertures.Values.Where(a => a.Shape != ApertureShape.Block))
        {
            apAttrs = SwitchAttributes(apAttrs, _layer.AttributeSets[ap.Attributes], "TA");
            Line($"%ADD{ap.Number}{ApertureText(ap)}*%");
        }
        if (apAttrs.Count > 0)
        {
            Line("%TD*%");
        }
        Line("G75*");
        var written = new HashSet<int>();
        foreach (Aperture ap in _layer.Apertures.Values.Where(a => a.Shape == ApertureShape.Block))
        {
            WriteBlock(ap, written, []);
        }
        WriteStore(_layer.Features);
        Line("M02*");
    }

    private void WriteBlock(Aperture ap, HashSet<int> written, HashSet<int> visiting)
    {
        if (written.Contains(ap.Number))
        {
            return;
        }
        if (!visiting.Add(ap.Number))
        {
            throw new InvalidOperationException($"블록 D{ap.Number}이(가) 자기 자신을 포함합니다.");
        }
        FeatureStore body = ap.Block!;
        for (int i = 0; i < body.Count; i++)
        {
            if ((FeatureKind)body.Kind[i] == FeatureKind.Flash && _layer.Apertures.TryGetValue(body.Aperture[i], out Aperture? inner) && inner.Shape == ApertureShape.Block)
            {
                WriteBlock(inner, written, visiting);
            }
        }
        // 블록 애퍼처 속성: 여는 줄 바로 앞에 %TA, 바로 뒤에 %TD로 지워 객체 속성과 섞이지 않게 한다.
        AttributeSet set = _layer.AttributeSets[ap.Attributes];
        foreach (KeyValuePair<string, ImmutableArray<string>> kv in set.Items)
        {
            Line($"%TA{Attr(kv.Key, kv.Value)}*%");
        }
        Line($"%ABD{ap.Number}*%");
        foreach (string name in set.Items.Keys)
        {
            Line($"%TD{name}*%");
            _attrs = _attrs.Without(name);
        }
        WriteStore(body);
        Line("%AB*%");
        written.Add(ap.Number);
        visiting.Remove(ap.Number);
    }

    private void WriteStore(FeatureStore s)
    {
        var srStart = s.StepRepeats.ToDictionary(r => r.FeatureStart);
        int srEnd = -1;
        for (int i = 0; i < s.Count; i++)
        {
            if (srStart.TryGetValue(i, out StepRepeat sr))
            {
                Line($"%SRX{sr.Nx}Y{sr.Ny}I{Dec(sr.Dx)}J{Dec(sr.Dy)}*%");
                srEnd = sr.FeatureStart + sr.FeatureCount - 1;
            }
            WriteFeature(s, i);
            if (i == srEnd)
            {
                Line("%SR*%");
                srEnd = -1;
            }
        }
    }

    private void WriteFeature(FeatureStore s, int i)
    {
        var kind = (FeatureKind)s.Kind[i];
        SetPolarity((Polarity)s.Polarity[i]);
        _attrs = SwitchAttributes(_attrs, _layer.AttributeSets[s.Attributes[i]], "TO");
        if (kind != FeatureKind.Region)
        {
            SetXform(_layer.Xforms[s.Xform[i]]);
            if (s.Aperture[i] != _aperture)
            {
                _aperture = s.Aperture[i];
                Line($"D{_aperture}*");
            }
        }
        switch (kind)
        {
            case FeatureKind.Flash:
                Coord(s.X0[i], s.Y0[i], forceOne: false);
                Line("D03*");
                break;
            case FeatureKind.Line:
                MoveTo(s.X0[i], s.Y0[i]);
                Mode(1);
                Coord(s.X1[i], s.Y1[i], forceOne: true);
                Line("D01*");
                break;
            case FeatureKind.Arc:
                MoveTo(s.X0[i], s.Y0[i]);
                Mode((s.Flags[i] & FeatureStore.FlagCounterClockwise) != 0 ? 3 : 2);
                Coord(s.X1[i], s.Y1[i], forceOne: false);
                _w.Write('I').Write(Num(s.Cx[i] - s.X0[i])).Write('J').Write(Num(s.Cy[i] - s.Y0[i]));
                Line("D01*");
                break;
            case FeatureKind.Region:
                WriteRegion(s, s.Region[i]);
                break;
        }
    }

    private void WriteRegion(FeatureStore s, int region)
    {
        Line("G36*");
        int c0 = s.RegionContourStart[region], cn = s.RegionContourCount[region];
        for (int ci = c0; ci < c0 + cn; ci++)
        {
            int v0 = s.ContourVertexStart[ci], vn = s.ContourVertexCount[ci];
            long px = 0, py = 0;
            for (int vi = v0; vi < v0 + vn; vi++)
            {
                RegionVertex v = s.GetVertex(vi);
                if (v.Segment == SegmentKind.Start)
                {
                    // 윤곽 시작은 같은 자리여도 D02를 꼭 쓴다(새 윤곽 표시).
                    Coord(v.X, v.Y, forceOne: false);
                    Line("D02*");
                }
                else if (v.Segment == SegmentKind.Line)
                {
                    Mode(1);
                    Coord(v.X, v.Y, forceOne: true);
                    Line("D01*");
                }
                else
                {
                    Mode(v.Segment == SegmentKind.ArcCounterClockwise ? 3 : 2);
                    Coord(v.X, v.Y, forceOne: false);
                    _w.Write('I').Write(Num(v.Cx - px)).Write('J').Write(Num(v.Cy - py));
                    Line("D01*");
                }
                px = v.X;
                py = v.Y;
            }
        }
        Line("G37*");
    }

    private void MoveTo(long x, long y)
    {
        if (x != _x || y != _y)
        {
            Coord(x, y, forceOne: false);
            Line("D02*");
        }
    }

    private void Mode(int g)
    {
        if (g != _interp)
        {
            _interp = g;
            _w.Write(g == 1 ? "G01" : g == 2 ? "G02" : "G03");
        }
    }

    /// <summary>바뀐 축만 쓴다. forceOne이면 둘 다 그대로여도 X를 쓴다(길이 0인 선).</summary>
    private void Coord(long x, long y, bool forceOne)
    {
        bool wx = x != _x, wy = y != _y;
        if (!wx && !wy && forceOne)
        {
            wx = true;
        }
        if (wx)
        {
            _w.Write('X').Write(Num(x));
        }
        if (wy)
        {
            _w.Write('Y').Write(Num(y));
        }
        _x = x;
        _y = y;
    }

    private void SetPolarity(Polarity p)
    {
        if (p != _polarity)
        {
            _polarity = p;
            Line(p == Polarity.Clear ? "%LPC*%" : "%LPD*%");
        }
    }

    private void SetXform(Xform x)
    {
        if (x.Mirror != _xform.Mirror)
        {
            Line(x.Mirror switch { Mirror.X => "%LMX*%", Mirror.Y => "%LMY*%", Mirror.XY => "%LMXY*%", _ => "%LMN*%" });
        }
        if (x.Rotation != _xform.Rotation)
        {
            Line($"%LR{DecText(x.Rotation)}*%");
        }
        if (x.Scale != _xform.Scale)
        {
            Line($"%LS{DecText(x.Scale)}*%");
        }
        _xform = x;
    }

    /// <summary>속성 상태를 target으로 맞춘다: 없어진 이름은 %TD, 바뀐 이름은 %TA/%TO.</summary>
    private AttributeSet SwitchAttributes(AttributeSet current, AttributeSet target, string code)
    {
        if (current.Equals(target))
        {
            return current;
        }
        foreach (string name in current.Items.Keys)
        {
            if (!target.Items.ContainsKey(name))
            {
                Line($"%TD{name}*%");
            }
        }
        foreach (KeyValuePair<string, ImmutableArray<string>> kv in target.Items)
        {
            if (!current.Items.TryGetValue(kv.Key, out ImmutableArray<string> old) || !old.SequenceEqual(kv.Value, StringComparer.Ordinal))
            {
                Line($"%{code}{Attr(kv.Key, kv.Value)}*%");
            }
        }
        return target;
    }

    private static string Attr(string name, IEnumerable<string> values)
    {
        var sb = new StringBuilder(name);
        foreach (string v in values)
        {
            sb.Append(',').Append(v);
        }
        return sb.ToString();
    }

    private string ApertureText(Aperture ap)
    {
        string Hole() => ap.Hole > 0 ? "X" + Dec(ap.Hole) : "";
        return ap.Shape switch
        {
            ApertureShape.Circle => $"C,{Dec(ap.SizeX)}{Hole()}",
            ApertureShape.Rectangle => $"R,{Dec(ap.SizeX)}X{Dec(ap.SizeY)}{Hole()}",
            ApertureShape.Obround => $"O,{Dec(ap.SizeX)}X{Dec(ap.SizeY)}{Hole()}",
            ApertureShape.Polygon => ap.Hole > 0 || ap.Rotation != 0
                ? $"P,{Dec(ap.SizeX)}X{ap.Vertices}X{DecText(ap.Rotation)}{Hole()}"
                : $"P,{Dec(ap.SizeX)}X{ap.Vertices}",
            ApertureShape.Macro => ap.MacroArgs.Length == 0 ? ap.MacroName! : $"{ap.MacroName},{string.Join('X', ap.MacroArgs.Select(DecText))}",
            _ => throw new InvalidOperationException("블록은 %AB로 씁니다."),
        };
    }

    // ---------------- 좌표 형식 ----------------

    /// <summary>모든 좌표가 정수로 떨어지는 가장 적은 소수 자리(최소값 이상), 정수 자리는 가장 큰 값에 맞춘다.</summary>
    private void ChooseFormat()
    {
        int maxDec = 6;
        int minDec = Math.Clamp(_options.MinimumDecimals ?? (_unit == LengthUnit.Millimeter ? 5 : 6), 0, maxDec);
        long per = Units.PerUnit(_unit);
        long maxAbs = 0;
        long gcd = 0;
        void Take(long v)
        {
            long a = Math.Abs(v);
            if (a > maxAbs)
            {
                maxAbs = a;
            }
            gcd = Gcd(gcd, a);
        }
        void TakeStore(FeatureStore s)
        {
            for (int i = 0; i < s.Count; i++)
            {
                var k = (FeatureKind)s.Kind[i];
                Take(s.X0[i]);
                Take(s.Y0[i]);
                if (k is FeatureKind.Line or FeatureKind.Arc)
                {
                    Take(s.X1[i]);
                    Take(s.Y1[i]);
                }
                if (k == FeatureKind.Arc)
                {
                    Take(s.Cx[i] - s.X0[i]);
                    Take(s.Cy[i] - s.Y0[i]);
                }
            }
            for (int ci = 0; ci < s.ContourVertexStart.Count; ci++)
            {
                int v0 = s.ContourVertexStart[ci], vn = s.ContourVertexCount[ci];
                for (int vi = v0; vi < v0 + vn; vi++)
                {
                    Take(s.VX[vi]);
                    Take(s.VY[vi]);
                    if (s.VSeg[vi] >= (byte)SegmentKind.ArcClockwise)
                    {
                        Take(s.VCx[vi] - s.VX[vi - 1]);
                        Take(s.VCy[vi] - s.VY[vi - 1]);
                    }
                }
            }
        }
        TakeStore(_layer.Features);
        foreach (Aperture ap in _layer.Apertures.Values)
        {
            if (ap.Block is not null)
            {
                TakeStore(ap.Block);
            }
        }

        _dec = maxDec;
        _exact = false;
        for (int d = minDec; d <= maxDec; d++)
        {
            long f = Units.CoordinateFactor(_unit, d);
            if (gcd % f == 0)
            {
                _dec = d;
                _exact = true;
                break;
            }
        }
        _factor = Units.CoordinateFactor(_unit, _dec);
        if (!_exact)
        {
            _warnings.Add($"일부 좌표가 소수 {maxDec}자리로 정확히 표현되지 않아 반올림했습니다({_unit}).");
        }
        long whole = maxAbs / per;
        // 앞자리 0을 생략하므로 정수 자리 수는 용량에 영향이 없다. 옛 읽기 프로그램 호환을 위해 최소 2자리.
        _int = Math.Max(2, whole == 0 ? 1 : (int)Math.Floor(Math.Log10(whole)) + 1);
        if (_int > 6)
        {
            _warnings.Add($"좌표가 너무 커서 정수 자리 {_int}자리를 씁니다(규격 권장 6자리 이하).");
        }
    }

    private static long Gcd(long a, long b)
    {
        while (b != 0)
        {
            (a, b) = (b, a % b);
        }
        return a;
    }

    private string Num(long units)
    {
        long n = units % _factor == 0 ? units / _factor : (long)Math.Round((double)units / _factor, MidpointRounding.AwayFromZero);
        return n.ToString(CultureInfo.InvariantCulture);
    }

    private string Dec(long units) => DecText(Units.ShortestDecimal(units, _unit));

    private static string DecText(decimal v) => v.ToString("0.############################", CultureInfo.InvariantCulture);

    private static string Sanitize(string s) => s.Replace('*', ' ').Replace('%', ' ').Replace('\n', ' ');

    private void Line(string s) => _w.Write(s).Write('\n');

    /// <summary>ASCII 전용 버퍼 쓰기(문자열 변환 없이 빠르게).</summary>
    private sealed class StreamWriterAscii(Stream stream)
    {
        private readonly byte[] _buf = new byte[1 << 16];
        private int _n;

        public long Written { get; private set; }

        public StreamWriterAscii Write(char c)
        {
            if (_n == _buf.Length)
            {
                Flush();
            }
            _buf[_n++] = (byte)c;
            return this;
        }

        public StreamWriterAscii Write(string s)
        {
            foreach (char c in s)
            {
                Write(c);
            }
            return this;
        }

        public void Flush()
        {
            stream.Write(_buf, 0, _n);
            Written += _n;
            _n = 0;
            stream.Flush();
        }
    }
}
