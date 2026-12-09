// Seed rows for the Statuses lookup table (applied via HasData in AppDbContext).
public static class Statuses
{
    public static readonly Status[] Seed =
    [
        new Status { Id = 1, Label = "Home",      SortOrder = 1 },
        new Status { Id = 2, Label = "At work",   SortOrder = 2 },
        new Status { Id = 3, Label = "At school", SortOrder = 3 },
    ];
}
