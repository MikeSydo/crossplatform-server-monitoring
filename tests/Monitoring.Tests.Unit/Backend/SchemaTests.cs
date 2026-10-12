namespace Monitoring.Tests.Unit.Backend;

/// <summary>Checks the result of applying the migrations to a clean database (add-db-migration verification).</summary>
[Collection(BackendCollection.Name)]
public class SchemaTests(BackendFixture backend)
{
    [Fact]
    public async Task Migrations_AreRecordedInTheAppSchema()
    {
        var applied = await backend.ScalarAsync<long>("SELECT count(*) FROM app.__ef_migrations_history");

        Assert.Equal(2, applied);
        Assert.Equal(0, await backend.ScalarAsync<long>(
            "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'public'"));
    }

    [Fact]
    public async Task MetricSample_IsAHypertableWithOneDayChunksAndCompression()
    {
        Assert.Equal(1, await backend.ScalarAsync<long>(
            "SELECT count(*) FROM timescaledb_information.hypertables WHERE hypertable_schema = 'telemetry' AND hypertable_name = 'metric_sample' AND compression_enabled"));
        Assert.Equal("1 day", await backend.ScalarAsync<string>(
            "SELECT time_interval::text FROM timescaledb_information.dimensions WHERE hypertable_schema = 'telemetry' AND hypertable_name = 'metric_sample' AND column_name = 'ts'"));
        Assert.Equal("series_id", await backend.ScalarAsync<string>(
            "SELECT segmentby FROM timescaledb_information.hypertable_compression_settings WHERE hypertable::text = 'telemetry.metric_sample'"));
        Assert.Equal("ts", await backend.ScalarAsync<string>(
            "SELECT trim(both '\"' from split_part(orderby, ' ', 1)) FROM timescaledb_information.hypertable_compression_settings WHERE hypertable::text = 'telemetry.metric_sample'"));
    }

    [Fact]
    public async Task MetricSample_CompressesChunksOlderThanSevenDays()
    {
        Assert.Equal("7 days", await backend.ScalarAsync<string>(
            "SELECT (config ->> 'compress_after') FROM timescaledb_information.jobs WHERE proc_name = 'policy_compression' AND hypertable_schema = 'telemetry' AND hypertable_name = 'metric_sample'"));
    }

    [Fact]
    public async Task MetricSample_PrimaryKeyIncludesTheTimeColumn()
    {
        var columns = await backend.ScalarAsync<string>(
            """
            SELECT string_agg(a.attname, ',' ORDER BY k.ord)
            FROM pg_index i
            JOIN pg_class c ON c.oid = i.indrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            CROSS JOIN LATERAL unnest(i.indkey) WITH ORDINALITY AS k(attnum, ord)
            JOIN pg_attribute a ON a.attrelid = c.oid AND a.attnum = k.attnum
            WHERE n.nspname = 'telemetry' AND c.relname = 'metric_sample' AND i.indisprimary
            """);

        Assert.Equal("series_id,ts", columns);
    }

    [Fact]
    public async Task LookupTables_AreSeededWithTheProtocolIds()
    {
        Assert.Equal("0:raw:none,1:swing:linear,2:deadband:step,3:gorilla:linear", await backend.ScalarAsync<string>(
            "SELECT string_agg(id || ':' || code || ':' || reconstruction, ',' ORDER BY id) FROM telemetry.codec_algorithm"));
        Assert.Equal(
            "1:cpu.usage:percent,2:mem.used:percent,3:disk.used:percent,4:net.rx:bytes_per_second,5:net.tx:bytes_per_second",
            await backend.ScalarAsync<string>(
                "SELECT string_agg(id || ':' || code || ':' || unit, ',' ORDER BY id) FROM telemetry.metric_kind"));
    }

    [Fact]
    public async Task IngestBatch_HasTheIdempotencyKey()
    {
        Assert.Equal(1, await backend.ScalarAsync<long>(
            """
            SELECT count(*) FROM pg_indexes
            WHERE schemaname = 'telemetry' AND tablename = 'ingest_batch'
              AND indexdef LIKE 'CREATE UNIQUE INDEX%(host_id, batch_uid)%'
            """));
    }

    [Fact]
    public async Task ForeignKeys_NeverCascade()
    {
        var nonRestrict = await backend.ScalarAsync<long>(
            """
            SELECT count(*) FROM pg_constraint c
            JOIN pg_namespace n ON n.oid = c.connamespace
            WHERE c.contype = 'f' AND n.nspname IN ('app', 'telemetry') AND c.confdeltype <> 'r'
            """);
        var total = await backend.ScalarAsync<long>(
            """
            SELECT count(*) FROM pg_constraint c
            JOIN pg_namespace n ON n.oid = c.connamespace
            WHERE c.contype = 'f' AND n.nspname IN ('app', 'telemetry')
            """);

        Assert.Equal(0, nonRestrict);
        Assert.Equal(7, total);
    }

    [Fact]
    public async Task HostStatus_IsConstrained()
    {
        await using var command = backend.DataSource.CreateCommand(
            "INSERT INTO app.host (id, display_name, status, created_at) VALUES (gen_random_uuid(), 'bad', 'Weird', now())");

        var error = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => command.ExecuteNonQueryAsync());

        Assert.Equal("ck_host_status", error.ConstraintName);
    }
}
