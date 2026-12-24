using TicketRadar.Core.Search;

namespace TicketRadar.Core.Entities;

public enum DialogStep
{
    Idle,
    Transport,
    From,
    To,
    Date,
    Filters,
    TimeInput,
    PriceInput,

    /// <summary>The admin is typing a message for all users.</summary>
    BroadcastInput,
}

public class DialogState
{
    public long UserId { get; set; }
    public BotUser User { get; set; } = null!;
    public DialogStep Step { get; set; }
    public SearchDraft Draft { get; set; } = SearchDraft.Empty;
    public DateTimeOffset UpdatedAt { get; set; }
}
