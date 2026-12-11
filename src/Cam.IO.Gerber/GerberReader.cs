using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Cam.Core;
using Cam.Core.Geometry;
using Cam.Core.Model;

namespace Cam.IO.Gerber;

/// <summary>
/// 거버 RS-274X 읽기. X2 속성(%TF %TA %TO %TD), 매크로(%AM), 블록(%AB), 반복(%SR), 애퍼처 변환(%LM %LR %LS),
/// 영역(G36/G37), 원호(G74/G75)와 옛 문법(G54, G70/G71, G90/G91, %IN %LN %IP %OF %SF %MI %IR, 뒤 0 생략, 증분 좌표)을 읽는다.
/// 좌표는 내부 정수 단위로 정확히 바꾼다. 규격에서 벗어난 곳은 멈추지 않고 경고로 남긴다.
/// </summary>
public sealed class GerberReader
{
    private readonly Layer _layer;
    private readonly byte[] _data;

    // 좌표 형식
    private bool _formatSet;
    private bool _unitSet;
    private int _intDigits = 2;
    private int _decDigits = 4;
    private bool _trailingZeroOmission;
    private bool _incremental;
    private long _coordFactor;

    // 그래픽 상태
    private long _x;
    private long _y;
    private int _aperture = -1;
    private Interp _interp = Interp.Linear;
    private QuadrantMode _quadrant = QuadrantMode.Unset;
    private Polarity _polarity = Polarity.Dark;
    private Mirror _mirror = Mirror.None;
    private decimal _rotation;
    private decimal _scale = 1m;
    private int _xformId;
    private int _lastOp = 1;
    private bool _warnedModalD01;
    private bool _warnedQuadrant;

    // 속성
    private AttributeSet _apAttrs = AttributeSet.Empty;
    private AttributeSet _objAttrs = AttributeSet.Empty;
    private int _objAttrId;

    // 영역
    private bool _inRegion;
    private readonly List<IReadOnlyList<RegionVertex>> _contours = [];
    private List<RegionVertex>? _contour;

    // 블록·반복
    private readonly Stack<(FeatureStore Store, int Number, int Attributes)> _blocks = new();
    private FeatureStore _store;
    private (int Start, int Nx, int Ny, long Dx, long Dy)? _sr;

    // 옛 이미지 변환(%OF %SF %MI %IR)
    private Affine _imageTransform = Affine.Identity;

    private int _line = 1;
    private bool _ended;

    private GerberReader(byte[] data, string name)
    {
        _data = data;
        _layer = new Layer { Name = name };
        _store = _layer.Features;
    }

    private enum Interp : byte
    {
        Linear,
        Clockwise,
        CounterClockwise,
    }

    private enum QuadrantMode : byte
    {
        Unset,
        Single,
        Multi,
    }

    public static Layer ReadFile(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        return Read(data, Path.GetFileNameWithoutExtension(path));
    }

    public static Layer Read(string text, string name = "layer") => Read(Encoding.UTF8.GetBytes(text), name);

    public static Layer Read(byte[] data, string name = "layer")
    {
        var r = new GerberReader(data, name);
        r.Run();
        return r._layer;
    }

    private void Run()
    {
        int i = 0;
        int n = _data.Length;
        while (i < n && !_ended)
        {
            byte c = _data[i];
            if (c == '\n')
            {
                _line++;
                i++;
                continue;
            }
            if (c is (byte)'\r' or (byte)' ' or (byte)'\t')
            {
                i++;
                continue;
            }
            if (c == '%')
            {
                int j = Array.IndexOf(_data, (byte)'%', i + 1);
                if (j < 0)
                {
                    Warn("닫히지 않은 % 명령");
                    break;
                }
                int startLine = _line;
                string content = Clean(_data.AsSpan(i + 1, j - i - 1), countLines: true);
                try
                {
                    Extended(content);
                }
                catch (Exception ex) when (ex is FormatException or OverflowException or InvalidOperationException or ArgumentException)
                {
                    Warn($"{startLine}행 % 명령을 읽지 못했습니다: {Short(content)} ({ex.Message})");
                }
                i = j + 1;
                continue;
            }
            int k = Array.IndexOf(_data, (byte)'*', i);
            if (k < 0)
            {
                string rest = Clean(_data.AsSpan(i), countLines: false);
                if (rest.Length > 0)
                {
                    Warn($"'*'로 끝나지 않은 마지막 명령: {Short(rest)}");
                }
                break;
            }
            ReadOnlySpan<byte> word = _data.AsSpan(i, k - i);
            int nl = word.Count((byte)'\n');
            try
            {
                Word(word);
            }
            catch (Exception ex) when (ex is FormatException or OverflowException or InvalidOperationException or ArgumentException)
            {
                Warn($"{_line}행 명령을 읽지 못했습니다: {Short(Clean(word, false))} ({ex.Message})");
            }
            _line += nl;
            i = k + 1;
        }
        Finish();
    }

    private void Finish()
    {
        if (_inRegion)
        {
            Warn("G37 없이 파일이 끝나 영역을 닫았습니다.");
            EndRegion();
        }
        while (_blocks.Count > 0)
        {
            Warn("%AB 블록이 닫히지 않아 닫았습니다.");
            EndBlock();
        }
        CloseStepRepeat();
        if (!_unitSet)
        {
            Warn("단위(%MO)가 없어 mm로 읽었습니다.");
        }
        if (!_formatSet)
        {
            Warn("좌표 형식(%FS)이 없어 2.4로 읽었습니다.");
        }
    }

    // ---------------- 일반 명령 (G/D/M + 좌표) ----------------

    private void Word(ReadOnlySpan<byte> raw)
    {
        // 줄바꿈·공백 제거
        Span<byte> buf = raw.Length <= 256 ? stackalloc byte[raw.Length] : new byte[raw.Length];
        int len = 0;
        foreach (byte b in raw)
        {
            if (b > ' ')
            {
                buf[len++] = b;
            }
        }
        ReadOnlySpan<byte> w = buf[..len];
        if (w.Length == 0)
        {
            return;
        }
        if (w.StartsWith("G04"u8) || w.StartsWith("G4"u8) && (w.Length == 2 || !char.IsAsciiDigit((char)w[2])))
        {
            return; // 주석
        }

        long? x = null, y = null, iOff = null, jOff = null;
        int? d = null;
        int p = 0;
        while (p < w.Length)
        {
            byte letter = w[p++];
            int start = p;
            while (p < w.Length && !IsLetter(w[p]))
            {
                p++;
            }
            ReadOnlySpan<byte> val = w[start..p];
            switch (letter)
            {
                case (byte)'G':
                    if (!Gcode(ParseInt(val)))
                    {
                        return;
                    }
                    break;
                case (byte)'D':
                    d = ParseInt(val);
                    break;
                case (byte)'M':
                    int m = ParseInt(val);
                    if (m is 2 or 0 or 30)
                    {
                        _ended = m != 0;
                    }
                    break;
                case (byte)'X':
                    x = ParseCoord(val);
                    break;
                case (byte)'Y':
                    y = ParseCoord(val);
                    break;
                case (byte)'I':
                    iOff = ParseCoord(val);
                    break;
                case (byte)'J':
                    jOff = ParseCoord(val);
                    break;
                case (byte)'N':
                    break; // 줄 번호
                default:
                    // 모르는 글자가 섞인 명령은 통째로 버린다(엉뚱한 도형을 만들지 않도록).
                    throw new FormatException($"알 수 없는 글자 '{(char)letter}'");
            }
        }

        if (d is >= 10)
        {
            if (!_layer.Apertures.ContainsKey(d.Value))
            {
                Warn($"{_line}행 정의되지 않은 애퍼처 D{d} 선택");
            }
            _aperture = d.Value;
            return;
        }

        bool hasCoord = x.HasValue || y.HasValue || iOff.HasValue || jOff.HasValue;
        if (d is null)
        {
            if (!hasCoord)
            {
                return;
            }
            if (!_warnedModalD01)
            {
                Warn($"{_line}행부터 D코드 없는 좌표가 있어 앞 동작(D0{_lastOp})으로 읽었습니다(옛 문법).");
                _warnedModalD01 = true;
            }
            d = _lastOp;
        }
        _lastOp = d.Value;

        // 좌표 계산 (증분·옛 이미지 변환 포함)
        long nx, ny;
        if (_incremental)
        {
            nx = _x + (x ?? 0);
            ny = _y + (y ?? 0);
        }
        else
        {
            nx = x.HasValue ? TransformX(x.Value, y ?? UntransformY()) : _x;
            ny = y.HasValue ? TransformY(x ?? UntransformX(), y.Value) : _y;
            if (_imageTransform.IsIdentity)
            {
                nx = x ?? _x;
                ny = y ?? _y;
            }
        }
        var from = new Pt(_x, _y);
        var to = new Pt(nx, ny);
        bool flipArc = false;
        if (!_imageTransform.IsIdentity && (iOff.HasValue || jOff.HasValue))
        {
            // 옛 이미지 변환은 원호 중심 오프셋에도 적용하고, 뒤집기면 원호 방향도 바뀐다.
            long i0 = iOff ?? 0, j0 = jOff ?? 0;
            iOff = (long)Math.Round(_imageTransform.A * i0 + _imageTransform.B * j0);
            jOff = (long)Math.Round(_imageTransform.C * i0 + _imageTransform.D * j0);
            flipArc = _imageTransform.Flips;
        }

        switch (d.Value)
        {
            case 1:
                Interpolate(from, to, iOff ?? 0, jOff ?? 0, iOff.HasValue || jOff.HasValue, flipArc);
                break;
            case 2:
                if (_inRegion)
                {
                    CloseContour();
                    _contour = [new RegionVertex(nx, ny, 0, 0, SegmentKind.Start)];
                }
                break;
            case 3:
                if (_inRegion)
                {
                    Warn($"{_line}행 영역 안의 플래시(D03)는 규격 밖이라 무시했습니다.");
                    break;
                }
                if (_aperture < 0)
                {
                    Warn($"{_line}행 애퍼처를 고르기 전에 플래시했습니다.");
                    break;
                }
                _store.AddFlash(_polarity, _aperture, to, _xformId, _objAttrId);
                break;
            default:
                Warn($"{_line}행 알 수 없는 D{d}");
                break;
        }
        _x = nx;
        _y = ny;
    }

    private void Interpolate(Pt from, Pt to, long i, long j, bool hasIJ, bool flipArc)
    {
        if (_interp == Interp.Linear)
        {
            if (_inRegion)
            {
                EnsureContour(from).Add(new RegionVertex(to.X, to.Y, 0, 0, SegmentKind.Line));
            }
            else if (CheckAperture())
            {
                _store.AddLine(_polarity, _aperture, from, to, _xformId, _objAttrId);
            }
            return;
        }
        bool ccw = (_interp == Interp.CounterClockwise) ^ flipArc;
        Pt center = ArcCenter(from, to, i, j, ccw, hasIJ);
        if (_inRegion)
        {
            EnsureContour(from).Add(new RegionVertex(to.X, to.Y, center.X, center.Y, ccw ? SegmentKind.ArcCounterClockwise : SegmentKind.ArcClockwise));
        }
        else if (CheckAperture())
        {
            _store.AddArc(_polarity, _aperture, from, to, center, ccw, _xformId, _objAttrId);
        }
    }

    private bool CheckAperture()
    {
        if (_aperture >= 0)
        {
            return true;
        }
        Warn($"{_line}행 애퍼처를 고르기 전에 그렸습니다.");
        return false;
    }

    /// <summary>
    /// 원호 중심. G75(다중 사분면): 시작 + (I, J). G74(단일 사분면): I·J 부호가 없으므로 네 후보 중
    /// 90° 이하이고 시작·끝 반지름 차가 가장 작은 것. 모드가 정해지지 않았으면 음수 I/J가 있으면 G75로,
    /// 아니면 G74 해가 맞으면 G74로 본다(경고).
    /// </summary>
    private Pt ArcCenter(Pt from, Pt to, long i, long j, bool ccw, bool hasIJ)
    {
        QuadrantMode mode = _quadrant;
        if (mode == QuadrantMode.Unset)
        {
            mode = i < 0 || j < 0 || from == to ? QuadrantMode.Multi : (SingleQuadrantCenter(from, to, i, j, ccw, out _) ? QuadrantMode.Single : QuadrantMode.Multi);
            if (!_warnedQuadrant)
            {
                Warn($"{_line}행 원호 전에 G74/G75가 없어 {(mode == QuadrantMode.Single ? "단일(G74)" : "다중(G75)")} 사분면으로 읽었습니다.");
                _warnedQuadrant = true;
            }
        }
        if (!hasIJ)
        {
            Warn($"{_line}행 I/J 없는 원호");
        }
        if (mode == QuadrantMode.Multi)
        {
            var c = new Pt(from.X + i, from.Y + j);
            CheckRadius(from, to, c);
            return c;
        }
        if (SingleQuadrantCenter(from, to, i, j, ccw, out Pt best))
        {
            return best;
        }
        Warn($"{_line}행 단일 사분면 원호의 중심을 정확히 찾지 못해 가장 가까운 후보를 썼습니다.");
        return best;
    }

    private static bool SingleQuadrantCenter(Pt from, Pt to, long i, long j, bool ccw, out Pt best)
    {
        long ai = Math.Abs(i), aj = Math.Abs(j);
        double bestErr = double.MaxValue;
        best = new Pt(from.X + ai, from.Y + aj);
        bool found = false;
        foreach ((long si, long sj) in new[] { (1L, 1L), (-1L, 1L), (1L, -1L), (-1L, -1L) })
        {
            var c = new Pt(from.X + si * ai, from.Y + sj * aj);
            double sweep = ArcMath.Sweep(from, to, c, ccw);
            if (sweep > Math.PI / 2 + 1e-6)
            {
                continue;
            }
            double err = Math.Abs(ArcMath.Distance(from, c) - ArcMath.Distance(to, c));
            if (err < bestErr)
            {
                bestErr = err;
                best = c;
                found = true;
            }
        }
        double r = ArcMath.Distance(from, best);
        return found && bestErr <= Math.Max(Units.DefaultTolerance, r * 1e-6);
    }

    private void CheckRadius(Pt from, Pt to, Pt c)
    {
        double r0 = ArcMath.Distance(from, c), r1 = ArcMath.Distance(to, c);
        double diff = Math.Abs(r0 - r1);
        if (diff > Math.Max(Units.PerMicrometer, r0 * 1e-4))
        {
            Warn($"{_line}행 원호 시작·끝 반지름이 {Units.ToMillimeters((long)diff):0.######}mm 다릅니다.");
        }
    }

    private List<RegionVertex> EnsureContour(Pt from)
    {
        if (_contour is null)
        {
            _contour = [new RegionVertex(from.X, from.Y, 0, 0, SegmentKind.Start)];
        }
        return _contour;
    }

    private void CloseContour()
    {
        if (_contour is null)
        {
            return;
        }
        if (_contour.Count >= 2)
        {
            RegionVertex first = _contour[0], last = _contour[^1];
            if (first.X != last.X || first.Y != last.Y)
            {
                Warn($"{_line}행 닫히지 않은 영역 윤곽을 직선으로 닫았습니다.");
                _contour.Add(new RegionVertex(first.X, first.Y, 0, 0, SegmentKind.Line));
            }
            _contours.Add(_contour);
        }
        _contour = null;
    }

    private void EndRegion()
    {
        CloseContour();
        if (_contours.Count > 0)
        {
            _store.AddRegion(_polarity, [.. _contours], _objAttrId);
        }
        _contours.Clear();
        _inRegion = false;
    }

    /// <summary>G 코드 처리. false면 이 명령의 나머지를 무시한다(주석).</summary>
    private bool Gcode(int g)
    {
        switch (g)
        {
            case 1: _interp = Interp.Linear; break;
            case 2: _interp = Interp.Clockwise; break;
            case 3: _interp = Interp.CounterClockwise; break;
            case 4: return false;
            case 36:
                if (_inRegion)
                {
                    Warn($"{_line}행 G36 중복");
                }
                _inRegion = true;
                _contour = null;
                break;
            case 37:
                if (!_inRegion)
                {
                    Warn($"{_line}행 G36 없이 G37");
                }
                EndRegion();
                break;
            case 74: _quadrant = QuadrantMode.Single; break;
            case 75: _quadrant = QuadrantMode.Multi; break;
            case 70: SetUnit(LengthUnit.Inch); break;
            case 71: SetUnit(LengthUnit.Millimeter); break;
            case 90: _incremental = false; break;
            case 91: _incremental = true; break;
            case 54:
            case 55:
                break; // 옛 문법: 애퍼처 선택·플래시 준비 접두사
            default:
                Warn($"{_line}행 알 수 없는 G{g:00}");
                break;
        }
        return true;
    }

    // ---------------- 확장 명령 (%...%) ----------------

    private void Extended(string content)
    {
        string[] parts = content.Split('*', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return;
        }
        if (parts[0].StartsWith("AM", StringComparison.Ordinal))
        {
            var macro = ApertureMacro.Parse(parts[0][2..], parts.Skip(1));
            if (_layer.Macros.ContainsKey(macro.Name))
            {
                Warn($"매크로 {macro.Name} 재정의");
            }
            _layer.AddMacro(macro);
            return;
        }
        foreach (string cmd in parts)
        {
            ExtendedOne(cmd);
        }
    }

    private void ExtendedOne(string cmd)
    {
        if (cmd.Length < 2)
        {
            return;
        }
        string code = cmd[..2];
        string arg = cmd[2..];
        switch (code)
        {
            case "FS": Format(arg); break;
            case "MO":
                SetUnit(arg switch
                {
                    "MM" => LengthUnit.Millimeter,
                    "IN" => LengthUnit.Inch,
                    _ => throw new FormatException($"알 수 없는 단위 {arg}"),
                });
                break;
            case "AD": DefineAperture(arg); break;
            case "AB": Block(arg); break;
            case "LP":
                _polarity = arg == "C" ? Polarity.Clear : Polarity.Dark;
                if (arg is not ("C" or "D"))
                {
                    Warn($"알 수 없는 극성 LP{arg}");
                }
                break;
            case "LM":
                _mirror = arg switch { "N" => Mirror.None, "X" => Mirror.X, "Y" => Mirror.Y, "XY" => Mirror.XY, _ => throw new FormatException($"LM{arg}") };
                UpdateXform();
                break;
            case "LR":
                _rotation = ParseDecimal(arg);
                UpdateXform();
                break;
            case "LS":
                _scale = ParseDecimal(arg);
                UpdateXform();
                break;
            case "SR": StepRepeat(arg); break;
            case "TF": FileAttribute(arg); break;
            case "TA":
            {
                (string name, ImmutableArray<string> values) = SplitAttribute(arg);
                _apAttrs = _apAttrs.With(name, values);
                break;
            }
            case "TO":
            {
                (string name, ImmutableArray<string> values) = SplitAttribute(arg);
                _objAttrs = _objAttrs.With(name, values);
                _objAttrId = _layer.AttributeSets.Intern(_objAttrs);
                break;
            }
            case "TD":
                if (arg.Length == 0)
                {
                    _apAttrs = AttributeSet.Empty;
                    _objAttrs = AttributeSet.Empty;
                }
                else
                {
                    _apAttrs = _apAttrs.Without(arg);
                    _objAttrs = _objAttrs.Without(arg);
                }
                _objAttrId = _layer.AttributeSets.Intern(_objAttrs);
                break;
            case "LN":
                _layer.Name = arg.Length > 0 ? arg : _layer.Name;
                break;
            case "IN":
                if (string.IsNullOrEmpty(_layer.Name))
                {
                    _layer.Name = arg;
                }
                break;
            case "IP":
                if (arg == "NEG")
                {
                    Warn("%IPNEG%(이미지 반전)은 옛 문법이며 반영하지 않았습니다.");
                }
                break;
            case "AS":
                if (arg != "AXBY")
                {
                    Warn($"%AS{arg}%(축 바꾸기)는 반영하지 않았습니다.");
                }
                break;
            case "OF": ImageOffset(arg); break;
            case "SF": ImageScale(arg); break;
            case "MI": ImageMirror(arg); break;
            case "IR": ImageRotate(arg); break;
            case "IJ":
            case "KO":
            case "SM":
            case "IO":
            case "PF":
                Warn($"%{code}%(옛 문법)은 무시했습니다.");
                break;
            default:
                Warn($"알 수 없는 확장 명령 %{Short(cmd)}%");
                break;
        }
    }

    private void Format(string arg)
    {
        // 예: LAX26Y26, TAX24Y24, LAN2X35Y35, LIX..., DAX...
        if (arg.Length < 2)
        {
            throw new FormatException("FS가 너무 짧습니다");
        }
        _trailingZeroOmission = arg[0] == 'T';
        if (arg[0] is not ('L' or 'T' or 'D'))
        {
            Warn($"FS 0 생략 방식 '{arg[0]}'을 L로 읽었습니다.");
        }
        _incremental = arg[1] == 'I';
        if (_incremental)
        {
            Warn("증분 좌표(FS ..I)는 옛 문법입니다.");
        }
        int xi = arg.IndexOf('X', StringComparison.Ordinal);
        int yi = arg.IndexOf('Y', StringComparison.Ordinal);
        if (xi < 0 || xi + 2 >= arg.Length)
        {
            throw new FormatException($"FS에 X 형식이 없습니다: {arg}");
        }
        _intDigits = arg[xi + 1] - '0';
        _decDigits = arg[xi + 2] - '0';
        if (yi > 0 && yi + 2 < arg.Length && (arg[yi + 1] - '0' != _intDigits || arg[yi + 2] - '0' != _decDigits))
        {
            Warn("FS의 X·Y 형식이 달라 X 형식으로 읽었습니다.");
        }
        _formatSet = true;
        _layer.SourceFormat = new CoordinateFormat(_intDigits, _decDigits);
        UpdateFactor();
    }

    private void SetUnit(LengthUnit unit)
    {
        if (_unitSet && unit != _layer.Unit && (_layer.Apertures.Count > 0 || _layer.Features.Count > 0))
        {
            Warn("파일 중간에 단위가 바뀌었습니다.");
        }
        _layer.Unit = unit;
        _unitSet = true;
        UpdateFactor();
    }

    private void UpdateFactor()
    {
        LengthUnit u = _layer.Unit;
        int maxDec = u == LengthUnit.Inch ? 7 : 8;
        if (_decDigits > maxDec)
        {
            Warn($"소수 {_decDigits}자리는 내부 단위로 정확하지 않아 반올림합니다.");
            _coordFactor = 0;
        }
        else
        {
            _coordFactor = Units.CoordinateFactor(u, _decDigits);
        }
    }

    private void DefineAperture(string arg)
    {
        // D10C,0.5X0.2 / D11R,1X2 / D12MACRO,1.5X2 / D13MACRO
        if (arg.Length < 2 || arg[0] != 'D')
        {
            throw new FormatException($"AD 형식 오류: {arg}");
        }
        int p = 1;
        while (p < arg.Length && char.IsAsciiDigit(arg[p]))
        {
            p++;
        }
        int number = int.Parse(arg.AsSpan(1, p - 1), NumberStyles.None, CultureInfo.InvariantCulture);
        int comma = arg.IndexOf(',', p);
        string name = comma < 0 ? arg[p..] : arg[p..comma];
        decimal[] values = comma < 0 ? [] : arg[(comma + 1)..].Split('X').Select(ParseDecimal).ToArray();
        long L(int idx) => idx < values.Length ? ToUnits(values[idx]) : 0;
        int attrs = _layer.AttributeSets.Intern(_apAttrs);

        Aperture ap;
        bool isMacro = _layer.Macros.ContainsKey(name);
        if (!isMacro && name == "C")
        {
            ap = new Aperture { Number = number, Shape = ApertureShape.Circle, SizeX = L(0), Hole = L(1), Attributes = attrs };
            if (values.Length > 2)
            {
                Warn($"D{number}: 사각 구멍 원 애퍼처는 옛 문법이라 구멍을 무시했습니다.");
            }
        }
        else if (!isMacro && name is "R" or "O")
        {
            ap = new Aperture { Number = number, Shape = name == "R" ? ApertureShape.Rectangle : ApertureShape.Obround, SizeX = L(0), SizeY = L(1), Hole = L(2), Attributes = attrs };
        }
        else if (!isMacro && name == "P")
        {
            ap = new Aperture
            {
                Number = number,
                Shape = ApertureShape.Polygon,
                SizeX = L(0),
                Vertices = values.Length > 1 ? (int)values[1] : 3,
                Rotation = values.Length > 2 ? values[2] : 0m,
                Hole = L(3),
                Attributes = attrs,
            };
        }
        else
        {
            if (!isMacro)
            {
                Warn($"D{number}: 정의되지 않은 매크로 {name}");
            }
            ap = new Aperture { Number = number, Shape = ApertureShape.Macro, MacroName = name, MacroArgs = [.. values], Attributes = attrs };
        }
        if (_layer.Apertures.ContainsKey(number))
        {
            Warn($"D{number} 재정의");
        }
        _layer.Apertures[number] = ap;
    }

    private void Block(string arg)
    {
        if (arg.Length == 0)
        {
            if (_blocks.Count == 0)
            {
                Warn("열리지 않은 %AB% 닫기");
                return;
            }
            EndBlock();
            return;
        }
        if (arg[0] != 'D')
        {
            throw new FormatException($"AB 형식 오류: {arg}");
        }
        int number = int.Parse(arg.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture);
        // 애퍼처 속성은 정의를 여는 순간의 것을 붙인다.
        _blocks.Push((_store, number, _layer.AttributeSets.Intern(_apAttrs)));
        _store = new FeatureStore();
    }

    private void EndBlock()
    {
        if (_inRegion)
        {
            Warn("블록 안 영역이 닫히지 않아 닫았습니다.");
            EndRegion();
        }
        (FeatureStore parent, int number, int attributes) = _blocks.Pop();
        FeatureStore content = _store;
        _store = parent;
        _layer.Apertures[number] = new Aperture
        {
            Number = number,
            Shape = ApertureShape.Block,
            Block = content,
            Attributes = attributes,
        };
    }

    private void StepRepeat(string arg)
    {
        CloseStepRepeat();
        if (arg.Length == 0)
        {
            return;
        }
        int nx = 1, ny = 1;
        decimal di = 0, dj = 0;
        foreach ((char key, string value) in SplitLetters(arg))
        {
            switch (key)
            {
                case 'X': nx = int.Parse(value, CultureInfo.InvariantCulture); break;
                case 'Y': ny = int.Parse(value, CultureInfo.InvariantCulture); break;
                case 'I': di = ParseDecimal(value); break;
                case 'J': dj = ParseDecimal(value); break;
            }
        }
        if (nx == 1 && ny == 1)
        {
            return;
        }
        if (_blocks.Count > 0)
        {
            Warn("블록 안 반복 배열은 규격 밖입니다.");
        }
        _sr = (_store.Count, nx, ny, ToUnits(di), ToUnits(dj));
    }

    private void CloseStepRepeat()
    {
        if (_sr is { } sr)
        {
            int count = _store.Count - sr.Start;
            if (count > 0)
            {
                _store.StepRepeats.Add(new Cam.Core.Model.StepRepeat(sr.Start, count, sr.Nx, sr.Ny, sr.Dx, sr.Dy));
            }
            _sr = null;
        }
    }

    private void FileAttribute(string arg)
    {
        (string name, ImmutableArray<string> values) = SplitAttribute(arg);
        _layer.FileAttributes.Add(new KeyValuePair<string, string[]>(name, [.. values]));
        if (name == ".FileFunction" && values.Length > 0)
        {
            ApplyFileFunction(values);
        }
    }

    private void ApplyFileFunction(ImmutableArray<string> v)
    {
        string f = v[0];
        _layer.Type = f switch
        {
            "Copper" => LayerType.Signal,
            "Plated" or "NonPlated" => LayerType.Drill,
            "Soldermask" => LayerType.SolderMask,
            "Legend" => LayerType.SilkScreen,
            "Paste" => LayerType.Paste,
            "Profile" => LayerType.Outline,
            "Coverlay" => LayerType.Coverlay,
            "Stiffener" => LayerType.Stiffener,
            _ => LayerType.Document,
        };
        foreach (string s in v)
        {
            _layer.Side = s switch
            {
                "Top" => LayerSide.Top,
                "Bot" => LayerSide.Bottom,
                "Inr" => LayerSide.Inner,
                _ => _layer.Side,
            };
        }
    }

    private static (string Name, ImmutableArray<string> Values) SplitAttribute(string arg)
    {
        string[] f = arg.Split(',');
        return (f[0], [.. f.Skip(1)]);
    }

    // 옛 이미지 변환: 좌표에만 반영한다.
    private void ImageOffset(string arg)
    {
        decimal a = 0, b = 0;
        foreach ((char key, string value) in SplitLetters(arg))
        {
            if (key == 'A') { a = ParseDecimal(value); }
            if (key == 'B') { b = ParseDecimal(value); }
        }
        Warn("%OF%(이미지 이동)은 옛 문법이며 좌표에 반영했습니다.");
        _imageTransform = _imageTransform.Then(Affine.Translation(ToUnits(a), ToUnits(b)));
    }

    private void ImageScale(string arg)
    {
        decimal a = 1, b = 1;
        foreach ((char key, string value) in SplitLetters(arg))
        {
            if (key == 'A') { a = ParseDecimal(value); }
            if (key == 'B') { b = ParseDecimal(value); }
        }
        if (a != 1 || b != 1)
        {
            Warn("%SF%(이미지 배율)은 옛 문법이며 좌표에만 반영했습니다(애퍼처 크기 제외).");
            _imageTransform = new Affine((double)a, 0, 0, (double)b, 0, 0).Then(_imageTransform);
        }
    }

    private void ImageMirror(string arg)
    {
        bool a = false, b = false;
        foreach ((char key, string value) in SplitLetters(arg))
        {
            if (key == 'A') { a = value == "1"; }
            if (key == 'B') { b = value == "1"; }
        }
        if (a || b)
        {
            Warn("%MI%(이미지 뒤집기)는 옛 문법이며 좌표에만 반영했습니다.");
            _imageTransform = new Affine(b ? -1 : 1, 0, 0, a ? -1 : 1, 0, 0).Then(_imageTransform);
        }
    }

    private void ImageRotate(string arg)
    {
        int deg = int.Parse(arg, CultureInfo.InvariantCulture);
        if (deg % 360 != 0)
        {
            Warn("%IR%(이미지 회전)은 옛 문법이며 좌표에만 반영했습니다.");
            _imageTransform = Affine.FromXform(new Xform(Mirror.None, deg, 1m)).Then(_imageTransform);
        }
    }

    private long TransformX(long x, long y) => (long)Math.Round(_imageTransform.A * x + _imageTransform.B * y + _imageTransform.Tx);

    private long TransformY(long x, long y) => (long)Math.Round(_imageTransform.C * x + _imageTransform.D * y + _imageTransform.Ty);

    // 변환이 있을 때 한 축만 주어지면 다른 축의 원래 값이 필요하다. 옛 문법 전용이라 현재 좌표로 근사한다.
    private long UntransformX() => _x;

    private long UntransformY() => _y;

    private void UpdateXform() => _xformId = _layer.Xforms.Intern(new Xform(_mirror, _rotation, _scale));

    // ---------------- 숫자 ----------------

    private long ParseCoord(ReadOnlySpan<byte> s)
    {
        if (s.Length == 0)
        {
            throw new FormatException("빈 좌표");
        }
        if (s.Contains((byte)'.'))
        {
            // 소수점이 있는 좌표(옛 문법): 파일 단위의 10진수로 읽는다.
            return ToUnits(decimal.Parse(Encoding.ASCII.GetString(s), NumberStyles.Float, CultureInfo.InvariantCulture));
        }
        bool neg = false;
        int p = 0;
        if (s[0] is (byte)'-' or (byte)'+')
        {
            neg = s[0] == '-';
            p = 1;
        }
        int digits = s.Length - p;
        long v = 0;
        for (int k = p; k < s.Length; k++)
        {
            int dgt = s[k] - '0';
            if ((uint)dgt > 9)
            {
                throw new FormatException($"좌표에 숫자가 아닌 글자: {Encoding.ASCII.GetString(s)}");
            }
            v = checked(v * 10 + dgt);
        }
        if (_trailingZeroOmission)
        {
            int total = _intDigits + _decDigits;
            for (int k = digits; k < total; k++)
            {
                v = checked(v * 10);
            }
        }
        long units = _coordFactor > 0
            ? checked(v * _coordFactor)
            : Units.FromDecimal(v / (decimal)Units.Pow10(_decDigits), _layer.Unit);
        return neg ? -units : units;
    }

    private long ToUnits(decimal value)
    {
        if (!Units.IsExact(value, _layer.Unit))
        {
            // 소수 자리가 너무 많은 값. 0.01nm로 반올림(경고는 한 번만).
            if (!_warnedRounding)
            {
                Warn($"{_line}행 값 {value}은(는) 0.01nm로 반올림됩니다.");
                _warnedRounding = true;
            }
        }
        return Units.FromDecimal(value, _layer.Unit);
    }

    private bool _warnedRounding;

    private static int ParseInt(ReadOnlySpan<byte> s)
    {
        int v = 0;
        foreach (byte b in s)
        {
            int d = b - '0';
            if ((uint)d > 9)
            {
                throw new FormatException($"정수가 아닙니다: {Encoding.ASCII.GetString(s)}");
            }
            v = checked(v * 10 + d);
        }
        return v;
    }

    private static decimal ParseDecimal(string s) => decimal.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);

    private static IEnumerable<(char Key, string Value)> SplitLetters(string arg)
    {
        int p = 0;
        while (p < arg.Length)
        {
            char key = arg[p++];
            int start = p;
            while (p < arg.Length && !char.IsAsciiLetter(arg[p]))
            {
                p++;
            }
            yield return (key, arg[start..p]);
        }
    }

    private static bool IsLetter(byte b) => (uint)((b | 0x20) - 'a') <= 'z' - 'a';

    private string Clean(ReadOnlySpan<byte> s, bool countLines)
    {
        var sb = new StringBuilder(s.Length);
        foreach (byte b in s)
        {
            if (b == '\n')
            {
                if (countLines)
                {
                    _line++;
                }
                continue;
            }
            if (b is (byte)'\r')
            {
                continue;
            }
            sb.Append((char)b);
        }
        return sb.ToString().Trim();
    }

    private static string Short(string s) => s.Length <= 60 ? s : s[..60] + "…";

    private void Warn(string message) => _layer.Warnings.Add(message);
}
