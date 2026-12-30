using System.Globalization;
using Island.Core.Motion;

namespace Island.Core.Tests.Motion;

/// <summary>Runs the generated expression text, in single precision as the compositor does, against the solver.</summary>
public class SpringExpressionTests
{
    [Theory, MemberData(nameof(SpringTests.Ratios), MemberType = typeof(SpringTests))]
    public void Compositor_expression_draws_the_same_curve_as_the_solver(double ratio)
    {
        var spring = Spring.FromPeriod(ratio, TimeSpan.FromSeconds(0.42));
        var track = SpringTrack.AtRest(180).Kick(TimeSpan.Zero, 1500, spring).Retarget(TimeSpan.Zero, 400, spring);
        var end = spring.SettleSeconds(track.StartValue - track.Target, track.StartVelocity, 0.1);
        for (var i = 0; i <= 60; i++)
        {
            var t = end * i / 50;
            var expected = t >= end ? 400 : track.At(TimeSpan.FromSeconds(t)).Value;
            Assert.Equal(expected, Evaluate(track, end, 180, t, 1, 0), 0.05);
        }
    }

    [Fact]
    public void Rebased_expression_starts_from_the_converted_value()
    {
        var spring = MotionProfile.Default.Content;
        var track = SpringTrack.AtRest(1.2).Rebase(TimeSpan.Zero, 0.5, 3).Retarget(TimeSpan.Zero, 1, spring);
        Assert.Equal(3.6, Evaluate(track, 1, 1.2, 0, 0.5, 3), 0.001);
        Assert.Equal(track.At(TimeSpan.FromSeconds(0.1)).Value, Evaluate(track, 1, 1.2, 0.1, 0.5, 3), 0.001);
        Assert.Equal(1, Evaluate(track, 1, 1.2, 1, 0.5, 3), 0.001);
    }

    private static double Evaluate(SpringTrack track, double end, double startingValue, double time, double gain, double shift)
    {
        var names = SpringExpression.Parameters(track, end, gain, shift).ToDictionary(p => p.Name, p => p.Value);
        names["this.StartingValue"] = (float)startingValue;
        names["s.t"] = (float)time;
        return new Parser(SpringExpression.Build(track.Spring, "s.t"), names).Run();
    }

    /// <summary>The subset of the expression language that is used: + - * / >= ?: unary minus and functions.</summary>
    private sealed class Parser(string text, Dictionary<string, float> names)
    {
        private int _at;

        public float Run()
        {
            var value = Conditional();
            Skip();
            Assert.Equal(text.Length, _at);
            return value;
        }

        private float Conditional()
        {
            var left = Sum();
            if (!Take(">=")) return left;
            var condition = left >= Sum();
            Assert.True(Take("?"));
            var yes = Conditional();
            Assert.True(Take(":"));
            var no = Conditional();
            return condition ? yes : no;
        }

        private float Sum()
        {
            var value = Product();
            while (true)
                if (Take("+")) value += Product();
                else if (Take("-")) value -= Product();
                else return value;
        }

        private float Product()
        {
            var value = Unary();
            while (true)
                if (Take("*")) value *= Unary();
                else if (Take("/")) value /= Unary();
                else return value;
        }

        private float Unary()
        {
            if (Take("-")) return -Unary();
            if (Take("("))
            {
                var inner = Conditional();
                Assert.True(Take(")"));
                return inner;
            }
            Skip();
            var start = _at;
            while (_at < text.Length && (char.IsLetterOrDigit(text[_at]) || text[_at] == '.')) _at++;
            var word = text[start.._at];
            if (float.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) return number;
            if (!Take("(")) return names[word];
            var argument = Conditional();
            float result = word switch
            {
                "Sin" => MathF.Sin(argument),
                "Cos" => MathF.Cos(argument),
                "Pow" when Take(",") => MathF.Pow(argument, Conditional()),
                _ => throw new InvalidOperationException(word),
            };
            Assert.True(Take(")"));
            return result;
        }

        private bool Take(string token)
        {
            Skip();
            if (string.CompareOrdinal(text, _at, token, 0, token.Length) != 0) return false;
            _at += token.Length;
            return true;
        }

        private void Skip()
        {
            while (_at < text.Length && text[_at] == ' ') _at++;
        }
    }
}
