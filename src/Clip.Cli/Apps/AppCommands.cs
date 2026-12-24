using System.ComponentModel;

using Clip.Cli.Internals;

using Spectre.Console;
using Spectre.Console.Cli;

namespace Clip.Cli.Apps;

/// <summary>
/// What the four <c>app</c> commands share: finding the database, and turning a failure
/// into one red line and exit code 1.
/// </summary>
public abstract class AppCommand<TSettings> : Command<TSettings>
    where TSettings : CommandSettings
{
    public sealed override int Execute(CommandContext context, TSettings settings)
    {
        var configuration = CliConfiguration.Load();
        var connectionString = CliConfiguration.ConnectionString(configuration);
        if (connectionString is null)
        {
            AnsiConsole.MarkupLine("[red]Clip:Database:ConnectionString is not configured.[/]");
            return 1;
        }

        try
        {
            return Run(new AppAdmin(connectionString), CliConfiguration.EnvironmentLabel(configuration), settings);
        }
        catch (Exception ex)
        {
            AnsiConsole.MarkupLine($"[red]{Markup.Escape(ex.Message)}[/]");
            return 1;
        }
    }

    private protected abstract int Run(AppAdmin admin, string environment, TSettings settings);
}

public sealed class AddAppCommand : AppCommand<AddAppCommand.Settings>
{
    public sealed class Settings : CommandSettings
    {
        [CommandArgument(0, "<handle>")]
        [Description("Short lowercase name for the app, for example mailer")]
        public string Handle { get; set; } = string.Empty;

        [CommandOption("--name <NAME>")]
        [Description("Display name, for example \"Example Mailer\". Defaults to the handle")]
        public string? Name { get; set; }
    }

    private protected override int Run(AppAdmin admin, string environment, Settings settings)
    {
        admin.AddApp(settings.Handle, settings.Name ?? settings.Handle);
        AnsiConsole.MarkupLine($"[green]Added app[/] [cyan]{Markup.Escape(settings.Handle)}[/].");
        return 0;
    }
}

public sealed class AddKeyCommand : AppCommand<AddKeyCommand.Settings>
{
    public sealed class Settings : CommandSettings
    {
        [CommandArgument(0, "<handle>")]
        [Description("The app the key is for")]
        public string Handle { get; set; } = string.Empty;

        [CommandOption("--label <LABEL>")]
        [Description("What the key is for, for example the server that will hold it")]
        public string? Label { get; set; }
    }

    private protected override int Run(AppAdmin admin, string environment, Settings settings)
    {
        var key = admin.AddKey(settings.Handle, environment, settings.Label);

        // Written plainly, with no markup or wrapping, so the key can be copied or piped.
        AnsiConsole.MarkupLine($"[green]Issued key[/] [cyan]{key.Prefix}[/] for [cyan]{Markup.Escape(settings.Handle)}[/].");
        AnsiConsole.MarkupLine("[yellow]This is the only time the key is shown. Store it now.[/]");
        Console.WriteLine(key.Value);
        return 0;
    }
}

public sealed class RevokeKeyCommand : AppCommand<RevokeKeyCommand.Settings>
{
    public sealed class Settings : CommandSettings
    {
        [CommandArgument(0, "<prefix>")]
        [Description("The 12-character prefix of the key to revoke")]
        public string Prefix { get; set; } = string.Empty;
    }

    private protected override int Run(AppAdmin admin, string environment, Settings settings)
    {
        if (!admin.RevokeKey(settings.Prefix))
        {
            AnsiConsole.MarkupLine($"[red]No live key has the prefix {Markup.Escape(settings.Prefix)}.[/]");
            return 1;
        }

        AnsiConsole.MarkupLine($"[green]Revoked key[/] [cyan]{Markup.Escape(settings.Prefix)}[/].");
        return 0;
    }
}

public sealed class AddDomainCommand : AppCommand<AddDomainCommand.Settings>
{
    public sealed class Settings : CommandSettings
    {
        [CommandArgument(0, "<handle>")]
        [Description("The app to grant the domain to")]
        public string Handle { get; set; } = string.Empty;

        [CommandArgument(1, "<domain>")]
        [Description("The sending domain as Mailgun knows it, for example mg.example.org")]
        public string Domain { get; set; } = string.Empty;
    }

    private protected override int Run(AppAdmin admin, string environment, Settings settings)
    {
        var added = admin.AddDomain(settings.Handle, settings.Domain);
        AnsiConsole.MarkupLine(added
            ? $"[green]Granted[/] [cyan]{Markup.Escape(settings.Domain)}[/] to [cyan]{Markup.Escape(settings.Handle)}[/]."
            : $"[cyan]{Markup.Escape(settings.Handle)}[/] already has [cyan]{Markup.Escape(settings.Domain)}[/].");
        return 0;
    }
}
