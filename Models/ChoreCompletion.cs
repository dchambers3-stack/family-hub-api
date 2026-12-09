using System.ComponentModel.DataAnnotations.Schema;
public class ChoreCompletion
{
    public int Id { get; set; }
    public int Points { get; set; }
    public DateOnly CompletedOn { get; set; }
    public DateTime CompletedAt { get; set; } = DateTime.UtcNow;

    public int ChoreId { get; set; }
    [ForeignKey(nameof(ChoreId))]
    public Chore? Chore { get; set; }

    public int MemberId { get; set; }
    [ForeignKey(nameof(MemberId))]
    public Member? Member { get; set; }
}
