using System.ComponentModel.DataAnnotations.Schema;
public class Chore
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public int Points { get; set; } = 10;
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public int AssigneeId { get; set; }
    [ForeignKey(nameof(AssigneeId))]
    public Member? Assignee { get; set; }
}
