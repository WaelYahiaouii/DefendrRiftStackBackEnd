using DefendrAntiCheatBackend.Hubs;
using DefendrAntiCheatBackend.Server;
using DefendrAntiCheatBackend.Services;
using Microsoft.AspNetCore.StaticFiles;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// Add SignalR
builder.Services.AddSignalR();

// Add CORS
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", policy =>
    {
        policy.AllowAnyOrigin()
              .AllowAnyMethod()
              .AllowAnyHeader();
    });
});

// Add custom services
builder.Services.AddSingleton<AuthService>();
builder.Services.AddSingleton<ScoreboardService>();

var app = builder.Build();

// Configure the HTTP request pipeline
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors("AllowAll");

// Serve static files (for scoreboard.html)
var staticFileOptions = new StaticFileOptions
{
    ContentTypeProvider = new FileExtensionContentTypeProvider()
};
app.UseStaticFiles(staticFileOptions);

// Map controllers
app.MapControllers();
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

// Map SignalR hub
app.MapHub<ScoreboardHub>("/hubs/scoreboard");

// Serve scoreboard.html for room codes
app.MapGet("/{serverCode}/scoreboard.html", async (string serverCode, HttpContext context) =>
{
    var templatesPath = Path.Combine(app.Environment.ContentRootPath, "Templates", "scoreboard.html");
    if (File.Exists(templatesPath))
    {
        var content = await File.ReadAllTextAsync(templatesPath);
        context.Response.ContentType = "text/html";
        await context.Response.WriteAsync(content);
    }
    else
    {
        context.Response.StatusCode = 404;
        await context.Response.WriteAsync("Scoreboard template not found");
    }
});

// Room-scoped aliases keep the scoreboard self-contained under /{serverCode}/scoreboard.html.
app.MapGet("/{serverCode}/api/snapshot", (string serverCode, ScoreboardService scoreboardService) =>
{
    var snapshot = scoreboardService.GetSnapshot(serverCode);
    return snapshot is null
        ? Results.NotFound(new { error = "Server code not found or no active game." })
        : Results.Ok(snapshot);
});

app.MapGet("/{serverCode}/api/team-summary", (string serverCode, ScoreboardService scoreboardService) =>
{
    var summary = scoreboardService.GetTeamSummary(serverCode);
    return summary is null
        ? Results.NotFound(new { error = "Server code not found." })
        : Results.Ok(summary);
});

app.MapGet("/{serverCode}/api/item-images", () => Results.Ok(ItemImageLoader.GetItemImagesResponse()));

app.Run();
