using IsekaiSim.Core.Sim;

namespace IsekaiSim.Game.Guild;

/// <summary>
/// プレイヤー用UIへ渡す依頼板の境界。
/// 世界真値、遠征開始、保存内部状態、および隊列・装備・経路・戦闘方針を
/// 指定または変更する操作は公開しない。帰還報告や提出済み計画の観測は許可する。
/// 将来ほかの間接介入を追加するときも、それぞれ別の境界として合成できる。
/// </summary>
public interface IGuildRequestBoard
{
    int Treasury { get; }
    int BoardCapacity { get; }
    long ElapsedDays { get; }
    CampaignDate CurrentDate { get; }
    IReadOnlyList<GuildRequestState> Board { get; }
    IReadOnlyList<GuildBelief> Beliefs { get; }
    IReadOnlyList<GuildReport> Reports { get; }
    IReadOnlyList<GuildPlayerEvent> Events { get; }

    string PostRequest(PostRequestCommand command);
    void WithdrawRequest(string requestId);
    GuildRequestState? FindRequest(string requestId);
    void ReviewBoard();
    void AdvanceDays(long days);
}
