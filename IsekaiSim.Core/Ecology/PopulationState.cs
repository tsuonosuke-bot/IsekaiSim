namespace IsekaiSim.Core.Ecology;

/// <summary>
/// ある地域における、ある種の個体群。
/// 「食う・食われる・繁殖する」の実体はここに宿る。
/// </summary>
public sealed class PopulationState
{
    public required SpeciesDefinition Species { get; init; }

    /// <summary>個体数。生産者の場合は生物量 (t) と同義。</summary>
    public double Count { get; set; }

    public double Biomass => Count * Species.UnitMass;

    /// <summary>直近ティックの満腹度 (0.0〜1.0)。生産者は環境適性を入れる。</summary>
    public double Satiation { get; set; } = 1.0;

    /// <summary>年代記の異常検知に使う移動平均。時定数はおよそ12年。</summary>
    public double Baseline { get; set; }

    /// <summary>この地域に定着してからの経過ティック。</summary>
    public int TicksEstablished { get; set; }

    // --- 1ティック内の作業用バッファ ---
    internal double PendingBirths;
    internal double PendingDeaths;
    internal double PendingPredationLoss;
    internal double PendingImmigrants;
    internal double PendingEmigrants;

    // --- 直近1ティックの増減の内訳。なぜ増えた／減ったかを後から問い詰めるため ---
    public double LastBirths { get; private set; }
    public double LastDeaths { get; private set; }
    public double LastPredationLoss { get; private set; }
    public double LastEmigrants { get; private set; }
    public double LastImmigrants { get; private set; }

    public bool IsExtinct => Count <= 0.0;

    /// <summary>ティックの終わりに、その季に何が起きたかを控える。</summary>
    internal void CaptureFlows()
    {
        LastBirths = PendingBirths;
        LastDeaths = PendingDeaths;
        LastPredationLoss = PendingPredationLoss;
        LastEmigrants = PendingEmigrants;
        LastImmigrants = PendingImmigrants;
    }

    internal void RestoreFlows(
        double births,
        double deaths,
        double predationLoss,
        double emigrants,
        double immigrants)
    {
        LastBirths = births;
        LastDeaths = deaths;
        LastPredationLoss = predationLoss;
        LastEmigrants = emigrants;
        LastImmigrants = immigrants;
        ClearPending();
    }

    public void UpdateBaseline(double alpha = 0.02)
    {
        if (Baseline <= 0.0)
        {
            Baseline = Count;
            return;
        }
        Baseline = Baseline * (1.0 - alpha) + Count * alpha;
    }

    internal void ClearPending()
    {
        PendingBirths = 0;
        PendingDeaths = 0;
        PendingPredationLoss = 0;
        PendingImmigrants = 0;
        PendingEmigrants = 0;
    }
}
