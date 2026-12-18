
using Microsoft.EntityFrameworkCore;
using OrderRefactoring_1.Data;
using OrderRefactoring_1.Repositories;
using OrderRefactoring_1.Services;
using OrderRefactoring_1.Services.Discounts;

var builder = WebApplication.CreateBuilder(args);

// Register Controllers
builder.Services.AddControllers();

// Configure SQLite Database
builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlite(
        builder.Configuration.GetConnectionString("DefaultConnection")));

// Register Repository
builder.Services.AddScoped<IOrderRepository, OrderRepository>();

// Register Service
builder.Services.AddScoped<IOrderService, OrderService>();
builder.Services.AddScoped<IDiscountStrategy, Save10DiscountStrategy>();
builder.Services.AddScoped<IDiscountStrategy, Save5DiscountStrategy>();
builder.Services.AddScoped<IDiscountStrategy, WelcomeDiscountStrategy>();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

// Seed development test data
if (app.Environment.IsDevelopment())
{
    using (var scope = app.Services.CreateScope())
    {
        var db = scope.ServiceProvider
         .GetRequiredService<ApplicationDbContext>();

      await db.Database.MigrateAsync();

      await SeedData.InitializeAsync(db);
    }
}

// Configure Middleware
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();

app.MapControllers();

app.Run();

public partial class Program { }
