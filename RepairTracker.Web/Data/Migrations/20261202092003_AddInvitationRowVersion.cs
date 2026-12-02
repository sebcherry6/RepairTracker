using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RepairTracker.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddInvitationRowVersion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                table: "Invitations",
                type: "rowversion",
                rowVersion: true,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "Invitations");
        }
    }
}
