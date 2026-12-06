using Clip.Cli.Internals;

using Spectre.Console;
using Spectre.Console.Cli;

namespace Clip.Cli.Migrations;

public sealed class MigrateCommand : Command<MigrateCommand.Settings>
{
    public sealed class Settings : CommandSettings
    {
        // No options today; the connection string and the migrations folder both come from
        // where the CLI is deployed.
    }

    public override int Execute(CommandContext context, Settings settings)
    {
        var connectionString = CliConfiguration.ConnectionString(CliConfiguration.Load());
        if (connectionString is null)
        {
            AnsiConsole.MarkupLine("[red]Clip:Database:ConnectionString is not configured.[/]");
            return 1;
        }

        var migrationsDirectory = Path.Combine(AppContext.BaseDirectory, "db", "migrations");
        var runner = new MigrationRunner(connectionString, migrationsDirectory);

        try
        {
            var applied = runner.Apply();

            if (applied.Count == 0)
            {
                AnsiConsole.MarkupLine("[green]No pending migrations.[/]");
                return 0;
            }

            AnsiConsole.MarkupLine($"[green]Applied {applied.Count} migration(s):[/]");
            foreach (var filename in applied)
                AnsiConsole.MarkupLine($"  [cyan]{Markup.Escape(filename)}[/]");

            return 0;
        }
        catch (Exception ex)
        {
            AnsiConsole.WriteException(ex, ExceptionFormats.ShortenEverything);
            return 1;
        }
    }
}
