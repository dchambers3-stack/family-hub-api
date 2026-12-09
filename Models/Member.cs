using System.ComponentModel.DataAnnotations.Schema;

public class Member
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Color { get; set; } = "#7d00fa";
    public int StatusId { get; set; } =  1;

    [ForeignKey(nameof(StatusId))]
    public Status Status { get; set; }
    public DateTime? StatusUpdatedAt { get; set; }
    public int SortOrder { get; set; }
}