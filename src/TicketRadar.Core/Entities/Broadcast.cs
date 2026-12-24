namespace TicketRadar.Core.Entities;

/// <summary>A message from the admin to every user. It is a draft until <see cref="StartedAt"/> is set.</summary>
public class Broadcast
{
    public long Id { get; set; }
    public required string Text { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }

    /// <summary>Users are served in id order, so after a restart sending continues behind this one.</summary>
    public long LastUserId { get; set; }

    public int Delivered { get; set; }
    public int Failed { get; set; }
}
