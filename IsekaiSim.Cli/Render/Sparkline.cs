namespace IsekaiSim.Cli.Render;

/// <summary>数列を1行のグラフにする。歴史の形を一目で見るための道具。</summary>
public static class Sparkline
{
    private static readonly char[] Blocks = { '▁', '▂', '▃', '▄', '▅', '▆', '▇', '█' };

    public static string Render(IReadOnlyList<double> values, int width = 60)
    {
        if (values.Count == 0) return string.Empty;

        var sampled = Resample(values, width);
        double max = sampled.Max();
        double min = 0.0; // 個体数は0を底にした方が絶滅が見える

        if (max <= min) return new string(Blocks[0], sampled.Count);

        var chars = new char[sampled.Count];
        for (int i = 0; i < sampled.Count; i++)
        {
            if (sampled[i] <= 0.0)
            {
                chars[i] = ' '; // 空白は「いない」を意味する
                continue;
            }

            double t = (sampled[i] - min) / (max - min);
            int index = (int)Math.Round(t * (Blocks.Length - 1));
            chars[i] = Blocks[Math.Clamp(index, 0, Blocks.Length - 1)];
        }

        return new string(chars);
    }

    private static List<double> Resample(IReadOnlyList<double> values, int width)
    {
        if (values.Count <= width) return values.ToList();

        var result = new List<double>(width);
        double bucket = (double)values.Count / width;

        for (int i = 0; i < width; i++)
        {
            int start = (int)(i * bucket);
            int end = (int)Math.Min(values.Count, Math.Ceiling((i + 1) * bucket));
            if (end <= start) end = start + 1;

            double sum = 0.0;
            for (int j = start; j < end && j < values.Count; j++) sum += values[j];
            result.Add(sum / (end - start));
        }

        return result;
    }
}
