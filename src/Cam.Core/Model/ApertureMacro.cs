using System.Globalization;
using System.Text;

namespace Cam.Core.Model;

/// <summary>
/// 애퍼처 매크로(%AM). 식은 파싱해서 보관하고, 다시 쓸 때는 정리된 원문을 쓴다.
/// 계산은 decimal(28자리)로 해서 반올림 오차 없이 원본과 같은 값을 낸다.
/// </summary>
public sealed class ApertureMacro
{
    public ApertureMacro(string name, IReadOnlyList<MacroStatement> statements)
    {
        Name = name;
        Statements = statements;
    }

    public string Name { get; }

    public IReadOnlyList<MacroStatement> Statements { get; }

    /// <summary>본문 원문(문장별, '*' 없이). 쓰기용.</summary>
    public IEnumerable<string> BodyText => Statements.Select(s => s.Text);

    /// <summary>"0 주석", "$4=$1x2", "1,1,$1,0,0" 같은 문장들을 파싱한다.</summary>
    public static ApertureMacro Parse(string name, IEnumerable<string> statements)
    {
        var list = new List<MacroStatement>();
        foreach (string raw in statements)
        {
            string text = raw.Trim();
            if (text.Length == 0)
            {
                continue;
            }
            if (text[0] == '0' && (text.Length == 1 || text[1] == ' ' || text[1] == ','))
            {
                list.Add(new MacroStatement(MacroStatementKind.Comment, text, 0, -1, []));
                continue;
            }
            string compact = RemoveWhitespace(text);
            if (compact[0] == '$')
            {
                int eq = compact.IndexOf('=');
                if (eq < 0)
                {
                    throw new FormatException($"매크로 {name}: 변수 정의에 '='가 없습니다: {text}");
                }
                int var = int.Parse(compact.AsSpan(1, eq - 1), NumberStyles.None, CultureInfo.InvariantCulture);
                MacroExpr e = MacroExpr.Parse(compact[(eq + 1)..]);
                list.Add(new MacroStatement(MacroStatementKind.Assign, compact, 0, var, [e]));
                continue;
            }
            string[] parts = compact.Split(',');
            int code = int.Parse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture);
            MacroExpr[] args = new MacroExpr[parts.Length - 1];
            for (int i = 1; i < parts.Length; i++)
            {
                args[i - 1] = MacroExpr.Parse(parts[i]);
            }
            list.Add(new MacroStatement(MacroStatementKind.Primitive, compact, code, -1, args));
        }
        return new ApertureMacro(name, list);
    }

    /// <summary>인자를 넣어 원시 도형 목록을 계산한다(값은 파일 단위).</summary>
    public IReadOnlyList<MacroPrimitive> Evaluate(IReadOnlyList<decimal> args)
    {
        var vars = new Dictionary<int, decimal>();
        for (int i = 0; i < args.Count; i++)
        {
            vars[i + 1] = args[i];
        }
        var result = new List<MacroPrimitive>();
        foreach (MacroStatement st in Statements)
        {
            switch (st.Kind)
            {
                case MacroStatementKind.Assign:
                    vars[st.Variable] = st.Args[0].Evaluate(vars);
                    break;
                case MacroStatementKind.Primitive:
                    decimal[] values = new decimal[st.Args.Length];
                    for (int i = 0; i < values.Length; i++)
                    {
                        values[i] = st.Args[i].Evaluate(vars);
                    }
                    result.Add(new MacroPrimitive(st.Code, values));
                    break;
            }
        }
        return result;
    }

    private static string RemoveWhitespace(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
        {
            if (!char.IsWhiteSpace(c))
            {
                sb.Append(c);
            }
        }
        return sb.ToString();
    }
}

public enum MacroStatementKind : byte
{
    Comment,
    Assign,
    Primitive,
}

public sealed record MacroStatement(MacroStatementKind Kind, string Text, int Code, int Variable, MacroExpr[] Args);

/// <summary>계산된 원시 도형: 코드(1 원, 4 외곽선, 5 다각형, 7 써멀, 20/21 선 …)와 값들.</summary>
public sealed record MacroPrimitive(int Code, decimal[] Values);

/// <summary>매크로 산술식: 숫자, $n, + - x / 괄호, 단항 +/-. 곱셈은 x 또는 X.</summary>
public abstract class MacroExpr
{
    public abstract decimal Evaluate(IReadOnlyDictionary<int, decimal> vars);

    public static MacroExpr Parse(string text)
    {
        var p = new Parser(text);
        MacroExpr e = p.ParseSum();
        if (p.Pos != text.Length)
        {
            throw new FormatException($"매크로 식을 끝까지 읽지 못했습니다: '{text}' ({p.Pos}번째 글자)");
        }
        return e;
    }

    private sealed class Num(decimal v) : MacroExpr
    {
        public override decimal Evaluate(IReadOnlyDictionary<int, decimal> vars) => v;
    }

    private sealed class Var(int n) : MacroExpr
    {
        public override decimal Evaluate(IReadOnlyDictionary<int, decimal> vars) => vars.TryGetValue(n, out decimal v) ? v : 0m;
    }

    private sealed class Neg(MacroExpr a) : MacroExpr
    {
        public override decimal Evaluate(IReadOnlyDictionary<int, decimal> vars) => -a.Evaluate(vars);
    }

    private sealed class Bin(char op, MacroExpr a, MacroExpr b) : MacroExpr
    {
        public override decimal Evaluate(IReadOnlyDictionary<int, decimal> vars)
        {
            decimal x = a.Evaluate(vars);
            decimal y = b.Evaluate(vars);
            return op switch
            {
                '+' => x + y,
                '-' => x - y,
                'x' => x * y,
                _ => y == 0m ? 0m : x / y,
            };
        }
    }

    private sealed class Parser(string s)
    {
        public int Pos;

        public MacroExpr ParseSum()
        {
            MacroExpr left = ParseProduct();
            while (Pos < s.Length && (s[Pos] == '+' || s[Pos] == '-'))
            {
                char op = s[Pos++];
                left = new Bin(op, left, ParseProduct());
            }
            return left;
        }

        private MacroExpr ParseProduct()
        {
            MacroExpr left = ParseUnary();
            while (Pos < s.Length && (s[Pos] == 'x' || s[Pos] == 'X' || s[Pos] == '/'))
            {
                char op = s[Pos++] == '/' ? '/' : 'x';
                left = new Bin(op, left, ParseUnary());
            }
            return left;
        }

        private MacroExpr ParseUnary()
        {
            if (Pos < s.Length && s[Pos] == '-')
            {
                Pos++;
                return new Neg(ParseUnary());
            }
            if (Pos < s.Length && s[Pos] == '+')
            {
                Pos++;
                return ParseUnary();
            }
            return ParseAtom();
        }

        private MacroExpr ParseAtom()
        {
            if (Pos >= s.Length)
            {
                throw new FormatException($"매크로 식이 비었습니다: '{s}'");
            }
            if (s[Pos] == '(')
            {
                Pos++;
                MacroExpr e = ParseSum();
                if (Pos >= s.Length || s[Pos] != ')')
                {
                    throw new FormatException($"매크로 식 괄호가 닫히지 않았습니다: '{s}'");
                }
                Pos++;
                return e;
            }
            if (s[Pos] == '$')
            {
                int start = ++Pos;
                while (Pos < s.Length && char.IsAsciiDigit(s[Pos]))
                {
                    Pos++;
                }
                return new Var(int.Parse(s.AsSpan(start, Pos - start), NumberStyles.None, CultureInfo.InvariantCulture));
            }
            int n0 = Pos;
            while (Pos < s.Length && (char.IsAsciiDigit(s[Pos]) || s[Pos] == '.'))
            {
                Pos++;
            }
            if (n0 == Pos)
            {
                throw new FormatException($"매크로 식에 알 수 없는 글자 '{s[Pos]}': '{s}'");
            }
            return new Num(decimal.Parse(s.AsSpan(n0, Pos - n0), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture));
        }
    }
}
