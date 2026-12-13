using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VFMS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddTransferReviews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TransferReviews",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrderId = table.Column<int>(type: "int", nullable: false),
                    GatewayReference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    ReceivedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    ResolvedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ResolvedByUserId = table.Column<string>(type: "nvarchar(128)", nullable: true),
                    ResolutionNote = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TransferReviews", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TransferReviews_ApplicationUsers_ResolvedByUserId",
                        column: x => x.ResolvedByUserId,
                        principalTable: "ApplicationUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TransferReviews_Orders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "Orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TransferReviews_GatewayReference",
                table: "TransferReviews",
                column: "GatewayReference",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TransferReviews_OrderId_ResolvedAt",
                table: "TransferReviews",
                columns: new[] { "OrderId", "ResolvedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_TransferReviews_ResolvedByUserId",
                table: "TransferReviews",
                column: "ResolvedByUserId");

            // Include open transfers recorded before this workflow. Extra transfers have a separate
            // internal order. Staff must find them under the original order number on the receipt.
            migrationBuilder.Sql("""
                INSERT INTO [TransferReviews]
                    ([OrderId], [GatewayReference], [Amount], [ReceivedAt], [Reason], [CreatedAt], [UpdatedAt], [IsDeleted])
                SELECT COALESCE(src.[OrderId], p.[OrderId]), p.[GatewayTransactionReference],
                       p.[RefundAmount], p.[PaidAt],
                       CASE WHEN p.[RefundReason] = 'KeyNotCollected' THEN 'KeyNotCollected'
                            WHEN src.[Id] IS NOT NULL THEN 'ExtraTransfer'
                            WHEN p.[AmountDue] <> p.[AmountReceived] THEN 'AmountMismatch'
                            WHEN p.[PaidAt] >= COALESCE(p.[PaymentExpiresAt], DATEADD(minute, 15, o.[CreatedAt])) THEN 'LateTransfer'
                            ELSE 'CheckoutUnfulfilled' END,
                       p.[CreatedAt], SYSUTCDATETIME(), 0
                FROM [PaymentTransactions] p
                LEFT JOIN [PaymentTransactions] src ON src.[Id] = p.[SourcePaymentTransactionId]
                INNER JOIN [Orders] o ON o.[Id] = COALESCE(src.[OrderId], p.[OrderId]) AND o.[IsDeleted] = 0
                WHERE p.[IsDeleted] = 0 AND p.[GatewayName] = 'SePay'
                  AND p.[RefundStatus] IN ('Pending', 'Failed')
                  AND p.[RefundReason] IN ('CheckoutUnfulfilled', 'KeyNotCollected')
                  AND p.[RefundAmount] > 0 AND p.[GatewayTransactionReference] IS NOT NULL AND p.[PaidAt] IS NOT NULL
                  AND (p.[SourcePaymentTransactionId] IS NULL OR src.[IsDeleted] = 0);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TransferReviews");
        }
    }
}
