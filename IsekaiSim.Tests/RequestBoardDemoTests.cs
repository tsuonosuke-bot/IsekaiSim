using System.Globalization;
using IsekaiSim.Cli.Data;
using IsekaiSim.Cli.Render;
using IsekaiSim.Core.Sim;

namespace IsekaiSim.Tests;

public sealed class RequestBoardDemoTests
{
    [Fact]
    public void AutomaticDemoExplainsIndirectControlWithoutLeakingWorldTruth()
    {
        string first = RunAutomatic();
        string second = RunAutomatic();

        Assert.Equal(first, second);
        Assert.Contains("あなたが決められないこと", first);
        Assert.Contains("提示14銀に対し、最低22銀", first);
        Assert.Contains("推定個体数: 600,000～800,000体", first);
        Assert.Contains("調査報告により最低額が14銀まで下がった", first);
        Assert.Contains("人、魔物、植物、天候は、依頼とは別に", first);
        Assert.Contains("あなたが直接決めたこと", first);
        Assert.Contains("冒険者に委ねたこと", first);
        Assert.Contains("世界に委ねたこと", first);
        Assert.DoesNotContain("700,000", first);
        Assert.DoesNotContain("d20", first);
        Assert.DoesNotContain("PV", first);
        Assert.DoesNotContain("AV", first);
        Assert.DoesNotContain("総物質", first);
        Assert.DoesNotContain("経路を選", first);
        Assert.DoesNotContain("パーティーを選", first);
        Assert.DoesNotContain("撤退方針を選", first);

        int seasonBoundary = first.IndexOf("季節境界", StringComparison.Ordinal);
        Assert.True(seasonBoundary >= 0);
        int nextReturn = first.IndexOf("アルファ隊 帰還報告", seasonBoundary, StringComparison.Ordinal);
        Assert.True(nextReturn > seasonBoundary);
        string beforeReturn = first[seasonBoundary..nextReturn];
        Assert.DoesNotContain("討伐確認", beforeReturn);
        Assert.DoesNotContain("依頼達成", beforeReturn);
    }

    [Fact]
    public void InteractiveDemoLetsThePlayerReadTheFirstReportBeforeChoosingTheSecondRequest()
    {
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        int exitCode = RequestBoardDemo.Run(
            BuildWorld(),
            TestWorldFactory.DataDirectory,
            automatic: false,
            new StringReader("1\n1\n1\n2\n2\n1\n"),
            output);

        string text = output.ToString();
        Assert.Equal(0, exitCode);
        int firstReport = text.IndexOf("アルファ隊 帰還報告", StringComparison.Ordinal);
        int secondChoice = text.IndexOf("── 依頼板 2/2 ──", StringComparison.Ordinal);
        Assert.True(firstReport >= 0 && secondChoice > firstReport);
        Assert.Contains("推定個体数: 600,000～800,000体", text);
        Assert.Contains("角兎1体討伐: 達成", text);
    }

    [Fact]
    public void InteractiveDemoRetriesInvalidInputAndEofExitsWithoutGuessing()
    {
        WorldState world = BuildWorld();
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        int success = RequestBoardDemo.Run(
            world,
            TestWorldFactory.DataDirectory,
            automatic: false,
            new StringReader("not-a-number\n2\n2\n2\n1\n1\n1\n"),
            output);

        Assert.Equal(0, success);
        Assert.Contains("1～3の番号を入力してください", output.ToString());
        Assert.Contains("角兎1体討伐: 達成", output.ToString());

        using var eofOutput = new StringWriter(CultureInfo.InvariantCulture);
        int eof = RequestBoardDemo.Run(
            BuildWorld(),
            TestWorldFactory.DataDirectory,
            automatic: false,
            new StringReader(string.Empty),
            eofOutput);

        Assert.Equal(2, eof);
        Assert.Contains("条件を推測せず試遊を終了", eofOutput.ToString());
    }

    private static string RunAutomatic()
    {
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        int exitCode = RequestBoardDemo.Run(
            BuildWorld(),
            TestWorldFactory.DataDirectory,
            automatic: true,
            new StringReader(string.Empty),
            output);
        Assert.Equal(0, exitCode);
        return output.ToString();
    }

    private static WorldState BuildWorld()
    {
        var warnings = new List<string>();
        WorldState world = MasterLoader.BuildWorld(
            TestWorldFactory.DataDirectory,
            seed: 20260810,
            warnings.Add);
        Assert.Empty(warnings);
        return world;
    }
}
