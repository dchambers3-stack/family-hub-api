
using Microsoft.EntityFrameworkCore;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Member> Members => Set<Member>();
    public DbSet<Chore> Chores => Set<Chore>();
    public DbSet<ChoreCompletion> ChoreCompletions => Set<ChoreCompletion>();
    public DbSet<GroceryItem> GroceryItems => Set<GroceryItem>();
    public DbSet<MealPlanDay> MealPlan => Set<MealPlanDay>();
    public DbSet<FamilyEvent> Events => Set<FamilyEvent>();
    public DbSet<Note> Notes => Set<Note>();
    public DbSet<Settings> Settings => Set<Settings>();
    public DbSet<Status> Status => Set<Status>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Member>().Property(m => m.Name).IsRequired();
        b.Entity<Chore>().Property(c => c.Title).IsRequired();
        b.Entity<GroceryItem>().Property(g => g.Name).IsRequired();
        b.Entity<Note>().Property(n => n.Text).IsRequired();

        // One completion per chore per day
        b.Entity<ChoreCompletion>()
            .HasIndex(c => new { c.ChoreId, c.CompletedOn }).IsUnique();

        // One dinner per day
        b.Entity<MealPlanDay>().HasIndex(m => m.PlanDate).IsUnique();

        // Deleting a chore or member shouldn't wipe history unexpectedly
        b.Entity<Chore>().HasOne(c => c.Assignee).WithMany()
            .HasForeignKey(c => c.AssigneeId).OnDelete(DeleteBehavior.Restrict);

        // Starter data (applied when the database is first created)
        b.Entity<Member>().HasData(
            new Member { Id = 1, Name = "Dad",    Color = "#3b6fd8", StatusId = 2, SortOrder = 1 },
            new Member { Id = 2, Name = "Mom",    Color = "#c23567", StatusId = 1, SortOrder = 2 },
            new Member { Id = 3, Name = "Iker",  Color = "#15795a", StatusId = 3, SortOrder = 3 }
            );

        b.Entity<Settings>().HasData(new Settings { Id = 1 });

        b.Entity<Status>().HasData(Statuses.Seed);

        b.Entity<Chore>().HasData(
            new Chore { Id = 1, Title = "Take out the trash",    AssigneeId = 1, Points = 10, SortOrder = 1 },
            new Chore { Id = 2, Title = "Load the dishwasher",   AssigneeId = 3, Points = 15, SortOrder = 2 },
            new Chore { Id = 4, Title = "Start a load of laundry", AssigneeId = 2, Points = 20, SortOrder = 4 });
    }
}