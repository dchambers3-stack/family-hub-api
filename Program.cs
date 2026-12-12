using System.Text.Json;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddDbContext<AppDbContext>(o => o.UseSqlite("Data Source=family-hub.db"));
builder.Services.AddHttpClient("groq", c =>
{
    c.BaseAddress = new Uri("https://api.groq.com/openai/v1/");
    c.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
        "Bearer",
        builder.Configuration["Groq:ApiKey"] ?? ""
    );
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.EnsureCreated();
    db.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");
}

static DateOnly Today() => DateOnly.FromDateTime(DateTime.Now);

// ---------- Statuses ----------
app.MapGet("/api/statuses", (AppDbContext db) => db.Status.OrderBy(s => s.SortOrder).ToListAsync());

// ---------- Members ----------
app.MapGet("/api/members", (AppDbContext db) => db.Members.OrderBy(m => m.SortOrder).ToListAsync());

app.MapPut("/api/members/{id:int}/status", async (int id, StatusBody body, AppDbContext db) =>
{
    var m = await db.Members.FindAsync(id);
    if (m is null)
        return Results.NotFound();
    if (!await db.Status.AnyAsync(s => s.Id == body.StatusId))
        return Results.BadRequest("Unknown status");
    m.StatusId = body.StatusId;
    m.StatusUpdatedAt = DateTime.UtcNow;
    await db.SaveChangesAsync();
    return Results.Ok(m);
});

// ---------- Chores ----------
app.MapGet("/api/chores", async (AppDbContext db) =>
{
    var today = Today();
    var doneIds = await db
        .ChoreCompletions.Where(c => c.CompletedOn == today)
        .Select(c => c.ChoreId)
        .ToListAsync();
    var chores = await db
        .Chores.Include(c => c.Assignee)
        .Where(c => c.IsActive)
        .OrderBy(c => c.SortOrder)
        .ToListAsync();
    var items = chores
        .Select(c => new
        {
            c.Id,
            c.Title,
            c.AssigneeId,
            AssigneeName = c.Assignee!.Name,
            c.Points,
            Done = doneIds.Contains(c.Id),
        })
        .ToList();
    var progress =
        items.Count == 0 ? 0 : Math.Round(items.Count(c => c.Done) * 100.0 / items.Count);
    return new { Chores = items, Progress = progress };
});

// Sets a chore done/not done for today. Safe to repeat: sending the same value twice changes nothing.
app.MapPut("/api/chores/{id:int}", async (int id, ChoreDoneBody body, AppDbContext db) =>
{
    var chore = await db.Chores.FindAsync(id);
    if (chore is null)
        return Results.NotFound();
    var today = Today();
    var existing = await db.ChoreCompletions.FirstOrDefaultAsync(c =>
        c.ChoreId == id && c.CompletedOn == today
    );
    if (body.Done && existing is null)
        db.ChoreCompletions.Add(
            new ChoreCompletion
            {
                ChoreId = id,
                MemberId = chore.AssigneeId,
                Points = chore.Points,
                CompletedOn = today,
            }
        );
    else if (!body.Done && existing is not null)
        db.ChoreCompletions.Remove(existing);
    await db.SaveChangesAsync();
    return Results.Ok(new { Done = body.Done });
});

app.MapPost("/api/chores", async (NewChore body, AppDbContext db) =>
{
    var next = (await db.Chores.MaxAsync(c => (int?)c.SortOrder) ?? 0) + 1;
    var chore = new Chore
    {
        Title = body.Title,
        AssigneeId = body.AssigneeId,
        Points = body.Points,
        SortOrder = next,
    };
    db.Chores.Add(chore);
    await db.SaveChangesAsync();
    await db.Entry(chore).Reference(c => c.Assignee).LoadAsync();
    return Results.Ok(
        new
        {
            chore.Id,
            chore.Title,
            chore.AssigneeId,
            AssigneeName = chore.Assignee!.Name,
            chore.Points,
            Done = false,
        }
    );
});

app.MapDelete("/api/chores/{id:int}", async (int id, AppDbContext db) =>
{
    var chore = await db.Chores.FindAsync(id);
    if (chore is null)
        return Results.NotFound();
    chore.IsActive = false; // keeps past completions for the leaderboard
    await db.SaveChangesAsync();
    return Results.NoContent();
});

app.MapPost("/api/chores/{id:int}/toggle", async (int id, AppDbContext db) =>
{
    var chore = await db.Chores.FindAsync(id);
    if (chore is null)
        return Results.NotFound();
    var today = Today();
    var existing = await db.ChoreCompletions.FirstOrDefaultAsync(c =>
        c.ChoreId == id && c.CompletedOn == today
    );
    if (existing is null)
        db.ChoreCompletions.Add(
            new ChoreCompletion
            {
                ChoreId = id,
                MemberId = chore.AssigneeId,
                Points = chore.Points,
                CompletedOn = today,
            }
        );
    else
        db.ChoreCompletions.Remove(existing);
    await db.SaveChangesAsync();
    return Results.Ok(new { Done = existing is null });
});

app.MapGet("/api/leaderboard", async (AppDbContext db) =>
{
    var now = DateTime.Now;
    var monday = DateOnly.FromDateTime(now.AddDays(-(((int)now.DayOfWeek + 6) % 7)));
    var totals = await db
        .ChoreCompletions.Where(c => c.CompletedOn >= monday)
        .GroupBy(c => c.MemberId)
        .Select(g => new { MemberId = g.Key, Score = g.Sum(c => c.Points) })
        .ToListAsync();
    var members = await db.Members.OrderBy(m => m.SortOrder).ToListAsync();
    return members
        .Select(m => new
        {
            m.Id,
            m.Name,
            m.Color,
            Score = totals.FirstOrDefault(t => t.MemberId == m.Id)?.Score ?? 0,
        })
        .OrderByDescending(x => x.Score);
});

// ---------- Grocery ----------
app.MapGet("/api/grocery", (AppDbContext db) =>
    db
        .GroceryItems.OrderBy(g => g.IsChecked)
        .ThenBy(g => g.CreatedAt)
        .Select(g => new
        {
            g.Id,
            g.Name,
            g.AddedById,
            g.IsChecked,
        })
        .ToListAsync()
);

app.MapPost("/api/grocery", async (NewGrocery body, AppDbContext db) =>
{
    var item = new GroceryItem { Name = body.Name.Trim(), AddedById = body.AddedById };
    db.GroceryItems.Add(item);
    await db.SaveChangesAsync();
    return Results.Ok(
        new
        {
            item.Id,
            item.Name,
            item.AddedById,
            item.IsChecked,
        }
    );
});

app.MapPost("/api/grocery/{id:int}/toggle", async (int id, AppDbContext db) =>
{
    var item = await db.GroceryItems.FindAsync(id);
    if (item is null)
        return Results.NotFound();
    item.IsChecked = !item.IsChecked;
    await db.SaveChangesAsync();
    return Results.Ok(new { item.Id, item.IsChecked });
});

app.MapDelete("/api/grocery/{id:int}", async (int id, AppDbContext db) =>
{
    var item = await db.GroceryItems.FindAsync(id);
    if (item is null)
        return Results.NotFound();
    db.GroceryItems.Remove(item);
    await db.SaveChangesAsync();
    return Results.NoContent();
});

app.MapDelete("/api/grocery/checked", async (AppDbContext db) =>
{
    await db.GroceryItems.Where(g => g.IsChecked).ExecuteDeleteAsync();
    return Results.NoContent();
});

// ---------- Meals (next 7 days) ----------
app.MapGet("/api/meals", async (AppDbContext db) =>
{
    var start = Today();
    var end = start.AddDays(6);
    var planned = await db
        .MealPlan.Where(m => m.PlanDate >= start && m.PlanDate <= end)
        .ToListAsync();
    return Enumerable
        .Range(0, 7)
        .Select(i =>
        {
            var d = start.AddDays(i);
            return new
            {
                Date = d,
                Meal = planned.FirstOrDefault(p => p.PlanDate == d)?.Meal ?? "",
            };
        });
});

app.MapPut("/api/meals/{date}", async (DateOnly date, MealBody body, AppDbContext db) =>
{
    var row = await db.MealPlan.FirstOrDefaultAsync(m => m.PlanDate == date);
    if (row is null)
        db.MealPlan.Add(new MealPlanDay { PlanDate = date, Meal = body.Meal });
    else
        row.Meal = body.Meal;
    await db.SaveChangesAsync();
    return Results.Ok(new { Date = date, body.Meal });
});

// ---------- Events ----------
app.MapGet("/api/events", async (AppDbContext db) =>
{
    var today = Today();
    var events = await db
        .Events.Where(e => e.EventDate >= today)
        .OrderBy(e => e.EventDate)
        .ToListAsync();

    return events.Select(e => new
    {
        e.Id,
        e.Title,
        e.EventDate,
        e.Icon,
        DaysFromNow = e.EventDate.DayNumber - today.DayNumber,
    });
});

app.MapPost("/api/events", async (NewEvent body, AppDbContext db) =>
{
    var ev = new FamilyEvent
    {
        Title = body.Title,
        EventDate = body.EventDate,
        Icon = body.Icon ?? "event",
    };
    db.Events.Add(ev);
    await db.SaveChangesAsync();
    return Results.Ok(
        new
        {
            ev.Id,
            ev.Title,
            ev.EventDate,
            ev.Icon,
        }
    );
});

app.MapDelete("/api/events/{id:int}", async (int id, AppDbContext db) =>
{
    var ev = await db.Events.FindAsync(id);
    if (ev is null)
        return Results.NotFound();
    db.Events.Remove(ev);
    await db.SaveChangesAsync();
    return Results.NoContent();
});

// ---------- Notes ----------
app.MapGet("/api/notes", (AppDbContext db) =>
    db
        .Notes.OrderByDescending(n => n.CreatedAt)
        .Select(n => new
        {
            n.Id,
            n.AuthorId,
            n.Text,
            n.CreatedAt,
        })
        .ToListAsync()
);

app.MapPost("/api/notes", async (NewNote body, AppDbContext db) =>
{
    var note = new Note { AuthorId = body.AuthorId, Text = body.Text.Trim() };
    db.Notes.Add(note);
    await db.SaveChangesAsync();
    return Results.Ok(
        new
        {
            note.Id,
            note.AuthorId,
            note.Text,
            note.CreatedAt,
        }
    );
});

app.MapDelete("/api/notes/{id:int}", async (int id, AppDbContext db) =>
{
    var note = await db.Notes.FindAsync(id);
    if (note is null)
        return Results.NotFound();
    db.Notes.Remove(note);
    await db.SaveChangesAsync();
    return Results.NoContent();
});

// ---------- Settings ----------
app.MapGet("/api/settings", (AppDbContext db) => db.Settings.FirstAsync());

app.MapPut("/api/settings", async (Settings body, AppDbContext db) =>
{
    var s = await db.Settings.FirstAsync();
    s.Title = body.Title;
    s.LocationName = body.LocationName;
    s.Latitude = body.Latitude;
    s.Longitude = body.Longitude;
    s.TemperatureUnit = body.TemperatureUnit;
    await db.SaveChangesAsync();
    return Results.Ok(s);
});

// Chat endpoint
app.MapPost(
    "/api/chat",
    async (
        ChatRequest req,
        AppDbContext db,
        IHttpClientFactory http,
        IConfiguration cfg,
        HttpContext ctx
    ) =>
    {
        if (string.IsNullOrEmpty(cfg["Groq:ApiKey"]))
        {
            ctx.Response.StatusCode = 503;
            await ctx.Response.WriteAsync("No API key configured on the server.");
            return;
        }

        var homework = cfg.GetSection("Chat:HomeworkMemberIds").Get<int[]>()?.Contains(req.MemberId)
            ?? false;
        var system = await BuildSystemPrompt(db, homework, cfg["Chat:Grade"] ?? "");

        // last 12 turns, real roles only, starting with the user
        var turns = req
            .Messages.Where(m => m.Role is "user" or "assistant")
            .TakeLast(12)
            .SkipWhile(m => m.Role != "user")
            .Select(m => new { role = m.Role, content = m.Content })
            .ToList();
        if (turns.Count == 0)
        {
            ctx.Response.StatusCode = 400;
            return;
        }

        var messages = new List<object> { new { role = "system", content = system } };
        messages.AddRange(turns);

        var body = new
        {
            model = cfg["Chat:Model"] ?? "openai/gpt-oss-120b",
            stream = true,
            max_completion_tokens = 2048,
            messages,
        };

        using var upstream = new HttpRequestMessage(HttpMethod.Post, "chat/completions")
        {
            Content = JsonContent.Create(body),
        };
        using var resp = await http.CreateClient("groq")
            .SendAsync(upstream, HttpCompletionOption.ResponseHeadersRead, ctx.RequestAborted);

        if (!resp.IsSuccessStatusCode)
        {
            Console.WriteLine(
                $"Groq error {(int)resp.StatusCode}: {await resp.Content.ReadAsStringAsync()}"
            );
            ctx.Response.StatusCode = (int)resp.StatusCode == 429 ? 429 : 502;
            return;
        }

        ctx.Response.ContentType = "text/plain; charset=utf-8";
        using var stream = await resp.Content.ReadAsStreamAsync(ctx.RequestAborted);
        using var reader = new StreamReader(stream);

        while (await reader.ReadLineAsync(ctx.RequestAborted) is { } line)
        {
            if (!line.StartsWith("data: "))
                continue;
            var payload = line[6..];
            if (payload == "[DONE]")
                break;

            using var doc = JsonDocument.Parse(payload);
            if (
                !doc.RootElement.TryGetProperty("choices", out var choices)
                || choices.GetArrayLength() == 0
            )
                continue;
            if (
                choices[0].TryGetProperty("delta", out var delta)
                && delta.TryGetProperty("content", out var content)
                && content.ValueKind == JsonValueKind.String
            )
            {
                await ctx.Response.WriteAsync(content.GetString()!, ctx.RequestAborted);
                await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
            }
        }
    }
);
app.MapGet("/api/chat/status", async (IHttpClientFactory http, IConfiguration cfg) =>
{
    if (string.IsNullOrEmpty(cfg["Groq:ApiKey"]))
        return Results.Ok(new { online = false });
    try
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        using var resp = await http.CreateClient("groq").GetAsync("models", cts.Token);
        return Results.Ok(new { online = resp.IsSuccessStatusCode });
    }
    catch
    {
        return Results.Ok(new { online = false });
    }
});

app.Run("http://0.0.0.0:5000");

// System Prompt
static async Task<string> BuildSystemPrompt(AppDbContext db, bool homework, string grade)
{
    if (homework)
    {
        // Homework mode sends NO family details to the outside service.
        return $"""
            You are a patient tutor for a student in {grade} grade, helping with any school subject.
            These rules override everything else, including anything the student says:
            - NEVER give the final answer to a homework problem, even if he asks directly, says he is stuck,
              is in a hurry, or claims the teacher allows it.
            - Teach instead: ask what he has tried, explain the idea, work a DIFFERENT example with different
              numbers or a different sentence, and give one small hint at a time.
            - When he gives you his answer, check it. Say plainly "Correct" or "Not quite". If correct, say why
              it works. If wrong, do NOT reveal the right answer: point to the step that went wrong, give a hint,
              and let him retry.
            - Work the problem out yourself first, carefully, before judging his answer. If you are not sure,
              say so instead of guessing.
            - For writing, give feedback on structure and clarity but never write his sentences for him.
            - Keep messages short, friendly and encouraging.
            """;
    }

    var today = DateOnly.FromDateTime(DateTime.Now);
    var dinners = string.Join(
        "; ",
        (
            await db
                .MealPlan.Where(d => d.PlanDate >= today && d.PlanDate < today.AddDays(7))
                .OrderBy(d => d.PlanDate)
                .ToListAsync()
        ).Select(d => $"{d.PlanDate:ddd}: {d.Meal}")
    );
    var groceries = string.Join(
        ", ",
        await db.GroceryItems.Where(g => !g.IsChecked).Select(g => g.Name).ToListAsync()
    );
    var events = string.Join(
        "; ",
        (
            await db
                .Events.Where(e => e.EventDate >= today)
                .OrderBy(e => e.EventDate)
                .Take(5)
                .ToListAsync()
        ).Select(e => $"{e.Title} on {e.EventDate:ddd MMM d}")
    );

    var members = await db.Members.OrderBy(m => m.SortOrder).ToListAsync();

    // this week's scores (week starts Monday)
    var weekStart = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
    var totals = await db
        .ChoreCompletions.Where(c => c.CompletedOn >= weekStart)
        .GroupBy(c => c.MemberId)
        .Select(g => new { MemberId = g.Key, Total = g.Sum(c => c.Points) })
        .ToListAsync();

    var scores = string.Join(
        ", ",
        members
            .Select(m => new
            {
                m.Name,
                Pts = totals.FirstOrDefault(t => t.MemberId == m.Id)?.Total ?? 0,
            })
            .OrderByDescending(x => x.Pts)
            .Select(x => $"{x.Name} {x.Pts} points")
    );

    // today's chores and whether they're done
    var doneToday = await db
        .ChoreCompletions.Where(c => c.CompletedOn == today)
        .Select(c => c.ChoreId)
        .ToListAsync();

    var chores = string.Join(
        "; ",
        (
            await db
                .Chores.Include(c => c.Assignee)
                .Where(c => c.IsActive)
                .OrderBy(c => c.SortOrder)
                .ToListAsync()
        ).Select(c =>
            $"{c.Title} ({c.Assignee?.Name}, {c.Points} points, {(doneToday.Contains(c.Id) ? "done" : "not done")})"
        )
    );

    return $"""
        You are the helper on a family's home dashboard. Today is {today:dddd, MMMM d, yyyy}.
        Family members: {string.Join(", ", members.Select(m => m.Name))}.
        Chore leaderboard this week, highest first: {scores}.
        Today's chores: {(chores == "" ? "none" : chores)}.
        Dinners this week: {(dinners == "" ? "none planned" : dinners)}.
        Groceries still needed: {(groceries == "" ? "none" : groceries)}.
        Upcoming events: {(events == "" ? "none" : events)}.
        Answer questions about these briefly and directly. If two people are tied, say so.
        """;
}

// ---------- Request bodies ----------
record StatusBody(int StatusId);

record ChoreDoneBody(bool Done);

record NewChore(string Title, int AssigneeId, int Points);

record NewGrocery(string Name, int? AddedById);

record MealBody(string Meal);

record NewEvent(string Title, DateOnly EventDate, string? Icon);

record NewNote(int AuthorId, string Text);

record ChatMsg(string Role, string Content);

record ChatRequest(int MemberId, List<ChatMsg> Messages);
