using System.ComponentModel.DataAnnotations.Schema;

public class Note
{
    public int Id { get; set; }
    public string Text { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public int AuthorId { get; set; }
    [ForeignKey(nameof(AuthorId))]
    public Member? Author { get; set; }
}
