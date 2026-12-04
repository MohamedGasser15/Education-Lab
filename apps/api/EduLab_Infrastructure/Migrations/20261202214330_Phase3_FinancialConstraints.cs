using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EduLab_Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Phase3_FinancialConstraints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddCheckConstraint(
                name: "CK_Payments_RefundedAmount_Lte_Amount",
                table: "Payments",
                sql: "[RefundedAmount] <= [Amount]");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Coupons_Percentage_Range",
                table: "Coupons",
                sql: "[DiscountType] <> 1 OR ([DiscountValue] > 0 AND [DiscountValue] <= 100)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Payments_RefundedAmount_Lte_Amount",
                table: "Payments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Coupons_Percentage_Range",
                table: "Coupons");
        }
    }
}
