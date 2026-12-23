using System.Globalization;

namespace SEdit.Core;

public delegate double Lookup(string name);

/// <summary>Numbers and names; + - * / %, comparisons, &amp;&amp; || !, ?:, math calls. True is 1.</summary>
public static class Expression
{
    public static Func<Lookup, double> Compile(string text)
    {
        var parser = new Parser(text);
        var result = parser.Ternary();
        parser.ExpectEnd();
        return result;
    }

    /// <summary>Names an expression reads (not function names). Throws FormatException on bad syntax.</summary>
    public static IReadOnlyList<string> NamesIn(string text)
    {
        var parser = new Parser(text);
        parser.Ternary();
        parser.ExpectEnd();
        return parser.Names;
    }

    private static double B(bool value) => value ? 1 : 0;

    private sealed class Parser(string text)
    {
        private int _pos;
        private int _depth;
        public List<string> Names { get; } = new();

        public void ExpectEnd()
        {
            Skip();
            if (_pos < text.Length) throw Error($"unexpected '{text[_pos]}'");
        }

        public Func<Lookup, double> Ternary()
        {
            if (++_depth > 100) throw Error("expression too deep");
            var condition = Or();
            if (Eat("?"))
            {
                var yes = Ternary();
                Expect(":");
                var no = Ternary();
                var test = condition;
                condition = v => test(v) != 0 ? yes(v) : no(v);
            }
            _depth--;
            return condition;
        }

        private Func<Lookup, double> Or()
        {
            var left = And();
            while (Eat("||"))
            {
                var a = left; var b = And();
                left = v => B(a(v) != 0 || b(v) != 0);
            }
            return left;
        }

        private Func<Lookup, double> And()
        {
            var left = Compare();
            while (Eat("&&"))
            {
                var a = left; var b = Compare();
                left = v => B(a(v) != 0 && b(v) != 0);
            }
            return left;
        }

        private Func<Lookup, double> Compare()
        {
            var a = Sum();
            if (Eat("<=")) { var b = Sum(); return v => B(a(v) <= b(v)); }
            if (Eat(">=")) { var b = Sum(); return v => B(a(v) >= b(v)); }
            if (Eat("==")) { var b = Sum(); return v => B(a(v) == b(v)); }
            if (Eat("!=")) { var b = Sum(); return v => B(a(v) != b(v)); }
            if (Eat("<")) { var b = Sum(); return v => B(a(v) < b(v)); }
            if (Eat(">")) { var b = Sum(); return v => B(a(v) > b(v)); }
            return a;
        }

        private Func<Lookup, double> Sum()
        {
            var left = Product();
            while (true)
            {
                var a = left;
                if (Eat("+")) { var b = Product(); left = v => a(v) + b(v); }
                else if (Eat("-")) { var b = Product(); left = v => a(v) - b(v); }
                else return left;
            }
        }

        private Func<Lookup, double> Product()
        {
            var left = Unary();
            while (true)
            {
                var a = left;
                if (Eat("*")) { var b = Unary(); left = v => a(v) * b(v); }
                else if (Eat("/")) { var b = Unary(); left = v => a(v) / b(v); }
                else if (Eat("%")) { var b = Unary(); left = v => a(v) % b(v); }
                else return left;
            }
        }

        private Func<Lookup, double> Unary()
        {
            if (++_depth > 100) throw Error("expression too deep");
            Func<Lookup, double> result;
            if (Eat("-")) { var a = Unary(); result = v => -a(v); }
            else if (Eat("!")) { var a = Unary(); result = v => B(a(v) == 0); }
            else result = Primary();
            _depth--;
            return result;
        }

        private Func<Lookup, double> Primary()
        {
            if (Eat("("))
            {
                var inner = Ternary();
                Expect(")");
                return inner;
            }

            Skip();
            int start = _pos;
            if (_pos < text.Length && (char.IsAsciiDigit(text[_pos]) || text[_pos] == '.'))
            {
                while (_pos < text.Length && (char.IsAsciiDigit(text[_pos]) || text[_pos] == '.')) _pos++;
                if (!double.TryParse(text[start.._pos], CultureInfo.InvariantCulture, out double number))
                    throw Error("bad number");
                return _ => number;
            }

            while (_pos < text.Length && (char.IsLetterOrDigit(text[_pos]) || text[_pos] is '_' or '.')) _pos++;
            if (start == _pos) throw Error("value expected");
            string name = text[start.._pos];

            if (name == "true") return _ => 1;
            if (name == "false") return _ => 0;
            if (Eat("(")) return Call(name);
            Names.Add(name);
            return v => v(name);
        }

        private Func<Lookup, double> Call(string name)
        {
            var args = new List<Func<Lookup, double>>();
            if (!Eat(")"))
            {
                do args.Add(Ternary()); while (Eat(","));
                Expect(")");
            }

            Func<double, double>? one = name switch
            {
                "abs" => Math.Abs, "sqrt" => Math.Sqrt, "round" => Math.Round,
                "floor" => Math.Floor, "ceil" => Math.Ceiling,
                "sin" => Math.Sin, "cos" => Math.Cos, "tan" => Math.Tan, "atan" => Math.Atan,
                _ => null
            };
            if (one != null && args.Count == 1) return v => one(args[0](v));
            if (name == "min" && args.Count == 2) return v => Math.Min(args[0](v), args[1](v));
            if (name == "max" && args.Count == 2) return v => Math.Max(args[0](v), args[1](v));
            throw Error($"unknown function or wrong argument count: {name}");
        }

        private void Skip()
        {
            while (_pos < text.Length && char.IsWhiteSpace(text[_pos])) _pos++;
        }

        private bool Eat(string token)
        {
            Skip();
            if (string.CompareOrdinal(text, _pos, token, 0, token.Length) != 0) return false;
            // Do not take "!" from "!=".
            if (token == "!" && _pos + 1 < text.Length && text[_pos + 1] == '=') return false;
            _pos += token.Length;
            return true;
        }

        private void Expect(string token)
        {
            if (!Eat(token)) throw Error($"'{token}' expected");
        }

        private FormatException Error(string message) => new($"{message} at {_pos} in \"{text}\"");
    }
}
