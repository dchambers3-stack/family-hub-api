using System.ComponentModel.DataAnnotations.Schema;

public class GroceryItem
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public bool IsChecked { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public int? AddedById { get; set; }
    [ForeignKey(nameof(AddedById))]
    public Member? AddedBy { get; set; }
}
