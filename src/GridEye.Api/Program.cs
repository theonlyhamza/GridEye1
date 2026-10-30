var builder = WebApplication.CreateBuilder(args);

// Register controller services
builder.Services.AddControllers();

// Register OpenAPI
builder.Services.AddOpenApi();

var app = builder.Build();

// Configure OpenAPI
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// HTTPS configuration
app.UseHttpsRedirection();

// Register controller endpoints
app.MapControllers();

app.Run();
