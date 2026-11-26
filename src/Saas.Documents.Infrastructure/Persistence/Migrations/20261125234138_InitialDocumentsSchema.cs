using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Saas.Documents.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialDocumentsSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "documents");

            migrationBuilder.CreateTable(
                name: "clinical_study_documents",
                schema: "documents",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    record_id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    encounter_id = table.Column<Guid>(type: "uuid", nullable: true),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    file_name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    content_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    file_size_bytes = table.Column<long>(type: "bigint", nullable: false),
                    file_size_kb = table.Column<int>(type: "integer", nullable: false),
                    sha256_hex = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    preview_note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    uploaded_by_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    uploaded_by_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    uploaded_by_role = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    uploaded_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_clinical_study_documents", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "document_access_audit",
                schema: "documents",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    event_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    actor_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    actor_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    actor_role = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    occurred_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_document_access_audit", x => x.id);
                    table.ForeignKey(
                        name: "FK_document_access_audit_clinical_study_documents_document_id",
                        column: x => x.document_id,
                        principalSchema: "documents",
                        principalTable: "clinical_study_documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "document_blobs",
                schema: "documents",
                columns: table => new
                {
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    content = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_document_blobs", x => x.document_id);
                    table.ForeignKey(
                        name: "FK_document_blobs_clinical_study_documents_document_id",
                        column: x => x.document_id,
                        principalSchema: "documents",
                        principalTable: "clinical_study_documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_documents_tenant_patient",
                schema: "documents",
                table: "clinical_study_documents",
                columns: new[] { "tenant_id", "patient_id" });

            migrationBuilder.CreateIndex(
                name: "ix_documents_tenant_record_uploaded",
                schema: "documents",
                table: "clinical_study_documents",
                columns: new[] { "tenant_id", "record_id", "uploaded_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_documents_tenant_uploader",
                schema: "documents",
                table: "clinical_study_documents",
                columns: new[] { "tenant_id", "uploaded_by_account_id" });

            migrationBuilder.CreateIndex(
                name: "ix_document_audit_doc_time",
                schema: "documents",
                table: "document_access_audit",
                columns: new[] { "document_id", "occurred_at_utc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "document_access_audit",
                schema: "documents");

            migrationBuilder.DropTable(
                name: "document_blobs",
                schema: "documents");

            migrationBuilder.DropTable(
                name: "clinical_study_documents",
                schema: "documents");
        }
    }
}
