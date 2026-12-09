using System.ComponentModel.DataAnnotations.Schema;

public class FamilyEvent
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public DateOnly EventDate { get; set; }
    public string Icon { get; set; } = "event";

    public int? CreatedById { get; set; }
    [ForeignKey(nameof(CreatedById))]
    public Member? CreatedBy { get; set; }
}
