
// using Microsoft.EntityFrameworkCore;
// using QuotesApi.Data;
// using QuotesApi.Models;

// namespace QuotesApi.Infrastructure;

// public static class DevelopmentUserSeeder
// {
//     public static async Task SeedDevelopmentUserAsync(
//         this WebApplication app,
//         CancellationToken cancellationToken)
//     {
//         if (!app.Environment.IsDevelopment())
//             return;

//         var email = app.Configuration["SeedUser:Email"];
//         var password = app.Configuration["SeedUser:Password"];

//         if (string.IsNullOrWhiteSpace(email) ||
//             string.IsNullOrWhiteSpace(password))
//             return;

//         await using var scope = app.Services.CreateAsyncScope();
//         var dbContext = scope.ServiceProvider
//             .GetRequiredService<ApplicationDbContext>();

//         var normalizedEmail = User.NormalizeEmail(email);

//         if (await dbContext.Users.AnyAsync(
//             user => user.Email == normalizedEmail,
//             cancellationToken))
//             return;

//         var user = new User(
//             normalizedEmail,
//             BCrypt.Net.BCrypt.HashPassword(password));

//         dbContext.Users.Add(user);

//         try
//         {
//             await dbContext.SaveChangesAsync(cancellationToken);
//         }
//         catch (DbUpdateException)
//         {
//             dbContext.Entry(user).State = EntityState.Detached;

//             var alreadyExists = await dbContext.Users
//                 .AsNoTracking()
//                 .AnyAsync(
//                     existing => existing.Email == normalizedEmail,
//                     cancellationToken);

//             if (!alreadyExists)
//                 throw;
//         }
//     }
// }






using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Infrastructure;

public static class DevelopmentUserSeeder
{
    public static async Task SeedDevelopmentUserAsync(
        this WebApplication app,
        CancellationToken cancellationToken)
    {
        if (!app.Environment.IsDevelopment())
            return;

        var email = app.Configuration["SeedUser:Email"];
        var password = app.Configuration["SeedUser:Password"];

        if (string.IsNullOrWhiteSpace(email) ||
            string.IsNullOrWhiteSpace(password))
            return;

        await using var scope = app.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider
            .GetRequiredService<ApplicationDbContext>();

        var normalizedEmail = User.NormalizeEmail(email);

        if (await dbContext.Users.AnyAsync(
            user => user.Email == normalizedEmail,
            cancellationToken))
            return;

        var user = new User(
            normalizedEmail,
            BCrypt.Net.BCrypt.HashPassword(password));

        dbContext.Users.Add(user);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            dbContext.Entry(user).State = EntityState.Detached;

            var alreadyExists = await dbContext.Users
                .AsNoTracking()
                .AnyAsync(
                    existing => existing.Email == normalizedEmail,
                    cancellationToken);

            if (!alreadyExists)
                throw;
        }
    }
}
