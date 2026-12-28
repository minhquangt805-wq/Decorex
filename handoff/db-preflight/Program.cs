using Npgsql;
var port = int.Parse(args[0]);
if (port is not (55440 or 55441)) throw new ArgumentException("Only isolated localhost PostgreSQL ports are allowed");
await using var db = new NpgsqlConnection($"Host=127.0.0.1;Port={port};Database=postgres;Username=postgres;Password=postgres_dev_only");
await db.OpenAsync();
await using var cmd = new NpgsqlCommand("SELECT EXISTS(SELECT 1 FROM pg_database WHERE datname='decorex_noel_handoff')",db);
Console.WriteLine((bool)(await cmd.ExecuteScalarAsync())! ? "EXISTS" : "ABSENT");
