using System.Globalization;
using System.Text.Json.Serialization;
using IsekaiSim.Core.Sim;

namespace IsekaiSim.Game.Combat;

/// <summary>XdY, XdY+Z, XdY-Z 形式のダイス。</summary>
public readonly record struct Dice
{
    public static readonly Dice Default = new(1, 4);

    public int Count { get; }
    public int Sides { get; }
    public int Modifier { get; }

    [JsonIgnore]
    public int Min => checked(Count + Modifier);

    [JsonIgnore]
    public int Max => checked(Count * Sides + Modifier);

    [JsonConstructor]
    public Dice(int count, int sides, int modifier = 0)
    {
        if (count <= 0)
            throw new ArgumentOutOfRangeException(nameof(count), count, "Dice count must be positive.");
        if (sides <= 0)
            throw new ArgumentOutOfRangeException(nameof(sides), sides, "Dice sides must be positive.");

        Count = count;
        Sides = sides;
        Modifier = modifier;
    }

    public int Roll(GameRandom random)
    {
        ArgumentNullException.ThrowIfNull(random);

        int total = Modifier;
        for (int i = 0; i < Count; i++)
            total = checked(total + random.Range(1, Sides + 1));
        return total;
    }

    public static int Roll(string? notation, GameRandom random) => Parse(notation).Roll(random);

    public static Dice Parse(string? notation)
    {
        if (string.IsNullOrWhiteSpace(notation))
            return Default;

        string value = notation.Trim().ToLowerInvariant();
        int dIndex = value.IndexOf('d');
        if (dIndex <= 0 || dIndex == value.Length - 1)
            return Default;

        if (!int.TryParse(value[..dIndex], NumberStyles.Integer, CultureInfo.InvariantCulture, out int count)
            || count <= 0)
            return Default;

        string remainder = value[(dIndex + 1)..];
        int signIndex = -1;
        for (int i = 1; i < remainder.Length; i++)
        {
            if (remainder[i] is '+' or '-')
            {
                signIndex = i;
                break;
            }
        }

        string sidesText = signIndex >= 0 ? remainder[..signIndex] : remainder;
        if (!int.TryParse(sidesText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int sides)
            || sides <= 0)
            return Default;

        int modifier = 0;
        if (signIndex >= 0
            && !int.TryParse(remainder[signIndex..], NumberStyles.Integer, CultureInfo.InvariantCulture, out modifier))
            return Default;

        return new Dice(count, sides, modifier);
    }

    public override string ToString() => Modifier switch
    {
        > 0 => $"{Count}d{Sides}+{Modifier}",
        < 0 => $"{Count}d{Sides}{Modifier}",
        _ => $"{Count}d{Sides}",
    };
}
