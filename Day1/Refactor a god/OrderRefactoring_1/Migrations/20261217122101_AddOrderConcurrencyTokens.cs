using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OrderRefactoring_1.Migrations
{
    /// <summary>
    /// Empty on purpose. Concurrency tokens change only the generated UPDATE
    /// statements, not the tables. This keeps the model snapshot current.
    /// </summary>
    public partial class AddOrderConcurrencyTokens : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
