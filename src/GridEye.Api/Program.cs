using GridEye.Api.Services;

var builder = WebApplication.CreateBuilder(args);

// Register controllers
builder.Services.AddControllers();

// Register camera snapshot service
builder.Services.AddSingleton<CameraSnapshotStore>();

// Register OpenAPI
builder.Services.AddOpenApi();

var app = builder.Build();

// Configure OpenAPI
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// Serve dashboard HTML, CSS and JavaScript
app.UseDefaultFiles();
app.UseStaticFiles();

// HTTPS
app.UseHttpsRedirection();

// Map API controllers
app.MapControllers();

app.Run();
