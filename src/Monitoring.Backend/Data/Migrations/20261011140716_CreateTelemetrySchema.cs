using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Monitoring.Backend.Data.Migrations
{
    /// <inheritdoc />
    public partial class CreateTelemetrySchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Assumes PostgreSQL with TimescaleDB 2.13+ (by_range) and a role allowed to create the extension.
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS timescaledb;");

            migrationBuilder.EnsureSchema(
                name: "telemetry");

            migrationBuilder.CreateTable(
                name: "codec_algorithm",
                schema: "telemetry",
                columns: table => new
                {
                    id = table.Column<short>(type: "smallint", nullable: false),
                    code = table.Column<string>(type: "text", nullable: false),
                    reconstruction = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_codec_algorithm", x => x.id);
                    table.CheckConstraint("ck_codec_algorithm_reconstruction", "reconstruction IN ('none', 'linear', 'step')");
                });

            migrationBuilder.CreateTable(
                name: "metric_kind",
                schema: "telemetry",
                columns: table => new
                {
                    id = table.Column<short>(type: "smallint", nullable: false),
                    code = table.Column<string>(type: "text", nullable: false),
                    unit = table.Column<string>(type: "text", nullable: false),
                    description = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_metric_kind", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "ingest_batch",
                schema: "telemetry",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    host_id = table.Column<Guid>(type: "uuid", nullable: false),
                    batch_uid = table.Column<Guid>(type: "uuid", nullable: false),
                    protocol_version = table.Column<short>(type: "smallint", nullable: false),
                    algorithm_id = table.Column<short>(type: "smallint", nullable: false),
                    payload_bytes = table.Column<int>(type: "integer", nullable: false),
                    first_ts = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_ts = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ingest_batch", x => x.id);
                    table.CheckConstraint("ck_ingest_batch_payload_bytes", "payload_bytes >= 0");
                    table.ForeignKey(
                        name: "fk_ingest_batch_codec_algorithm",
                        column: x => x.algorithm_id,
                        principalSchema: "telemetry",
                        principalTable: "codec_algorithm",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ingest_batch_host",
                        column: x => x.host_id,
                        principalSchema: "app",
                        principalTable: "host",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "metric_series",
                schema: "telemetry",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    host_id = table.Column<Guid>(type: "uuid", nullable: false),
                    metric_kind_id = table.Column<short>(type: "smallint", nullable: false),
                    instance = table.Column<string>(type: "text", nullable: false),
                    last_knot_ts = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_knot_value = table.Column<double>(type: "double precision", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_metric_series", x => x.id);
                    table.ForeignKey(
                        name: "fk_metric_series_host",
                        column: x => x.host_id,
                        principalSchema: "app",
                        principalTable: "host",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_metric_series_metric_kind",
                        column: x => x.metric_kind_id,
                        principalSchema: "telemetry",
                        principalTable: "metric_kind",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "batch_series",
                schema: "telemetry",
                columns: table => new
                {
                    series_id = table.Column<int>(type: "integer", nullable: false),
                    batch_id = table.Column<long>(type: "bigint", nullable: false),
                    epsilon = table.Column<double>(type: "double precision", nullable: false),
                    raw_point_count = table.Column<int>(type: "integer", nullable: false),
                    knot_count = table.Column<int>(type: "integer", nullable: false),
                    anchor_count = table.Column<int>(type: "integer", nullable: false),
                    encoded_bytes = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_batch_series", x => new { x.series_id, x.batch_id });
                    table.CheckConstraint("ck_batch_series_counts", "raw_point_count >= 0 AND knot_count >= 0 AND anchor_count >= 0 AND encoded_bytes >= 0");
                    table.CheckConstraint("ck_batch_series_epsilon", "epsilon >= 0");
                    table.ForeignKey(
                        name: "fk_batch_series_ingest_batch",
                        column: x => x.batch_id,
                        principalSchema: "telemetry",
                        principalTable: "ingest_batch",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_batch_series_metric_series",
                        column: x => x.series_id,
                        principalSchema: "telemetry",
                        principalTable: "metric_series",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "metric_sample",
                schema: "telemetry",
                columns: table => new
                {
                    series_id = table.Column<int>(type: "integer", nullable: false),
                    ts = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    value = table.Column<double>(type: "double precision", nullable: false),
                    kind = table.Column<short>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_metric_sample", x => new { x.series_id, x.ts });
                    table.CheckConstraint("ck_metric_sample_kind", "kind IN (0, 1, 2)");
                    table.ForeignKey(
                        name: "fk_metric_sample_metric_series",
                        column: x => x.series_id,
                        principalSchema: "telemetry",
                        principalTable: "metric_series",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                schema: "telemetry",
                table: "codec_algorithm",
                columns: new[] { "id", "code", "reconstruction" },
                values: new object[,]
                {
                    { (short)0, "raw", "none" },
                    { (short)1, "swing", "linear" },
                    { (short)2, "deadband", "step" },
                    { (short)3, "gorilla", "linear" }
                });

            migrationBuilder.InsertData(
                schema: "telemetry",
                table: "metric_kind",
                columns: new[] { "id", "code", "description", "unit" },
                values: new object[,]
                {
                    { (short)1, "cpu.usage", null, "percent" },
                    { (short)2, "mem.used", null, "percent" },
                    { (short)3, "disk.used", null, "percent" },
                    { (short)4, "net.rx", null, "bytes_per_second" },
                    { (short)5, "net.tx", null, "bytes_per_second" }
                });

            migrationBuilder.CreateIndex(
                name: "ix_batch_series_batch_id",
                schema: "telemetry",
                table: "batch_series",
                column: "batch_id");

            migrationBuilder.CreateIndex(
                name: "uq_codec_algorithm_code",
                schema: "telemetry",
                table: "codec_algorithm",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_ingest_batch_algorithm_id",
                schema: "telemetry",
                table: "ingest_batch",
                column: "algorithm_id");

            migrationBuilder.CreateIndex(
                name: "uq_ingest_batch_host_batch_uid",
                schema: "telemetry",
                table: "ingest_batch",
                columns: new[] { "host_id", "batch_uid" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "uq_metric_kind_code",
                schema: "telemetry",
                table: "metric_kind",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_metric_series_metric_kind_id",
                schema: "telemetry",
                table: "metric_series",
                column: "metric_kind_id");

            migrationBuilder.CreateIndex(
                name: "uq_metric_series_host_kind_instance",
                schema: "telemetry",
                table: "metric_series",
                columns: new[] { "host_id", "metric_kind_id", "instance" },
                unique: true);

            // metric_sample becomes a hypertable with 1-day chunks. The primary key (series_id, ts) already contains ts.
            migrationBuilder.Sql(
                "SELECT create_hypertable('telemetry.metric_sample', by_range('ts', INTERVAL '1 day'), if_not_exists => TRUE);");

            // Compression is segmented by series so one series stays contiguous inside a compressed chunk.
            migrationBuilder.Sql(
                "ALTER TABLE telemetry.metric_sample SET (timescaledb.compress, timescaledb.compress_segmentby = 'series_id', timescaledb.compress_orderby = 'ts');");

            migrationBuilder.Sql(
                "SELECT add_compression_policy('telemetry.metric_sample', INTERVAL '7 days', if_not_exists => TRUE);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "batch_series",
                schema: "telemetry");

            migrationBuilder.DropTable(
                name: "metric_sample",
                schema: "telemetry");

            migrationBuilder.DropTable(
                name: "ingest_batch",
                schema: "telemetry");

            migrationBuilder.DropTable(
                name: "metric_series",
                schema: "telemetry");

            migrationBuilder.DropTable(
                name: "codec_algorithm",
                schema: "telemetry");

            migrationBuilder.DropTable(
                name: "metric_kind",
                schema: "telemetry");
        }
    }
}
