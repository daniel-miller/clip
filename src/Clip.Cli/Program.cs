using Clip.Cli.Apps;
using Clip.Cli.Migrations;

using Spectre.Console.Cli;

namespace Clip.Cli;

public class Program
{
    public static Task<int> Main(string[] args)
    {
        var app = new CommandApp();

        app.Configure(config =>
        {
            config.SetApplicationName("Clip.Cli");

            config.AddCommand<MigrateCommand>("migrate")
                .WithDescription("Apply pending database migrations from db/migrations/");

            config.AddBranch("app", apps =>
            {
                apps.SetDescription("Manage the applications allowed to send through Clip");

                apps.AddCommand<AddAppCommand>("add")
                    .WithDescription("Register a calling application")
                    .WithExample(new[] { "app", "add", "mailer", "--name", "Example Mailer" });

                apps.AddCommand<AddKeyCommand>("add-key")
                    .WithDescription("Issue a key for an app. The key is shown once")
                    .WithExample(new[] { "app", "add-key", "mailer", "--label", "web-01" });

                apps.AddCommand<RevokeKeyCommand>("revoke-key")
                    .WithDescription("Revoke a key by its prefix")
                    .WithExample(new[] { "app", "revoke-key", "0a1b2c3d4e5f" });

                apps.AddCommand<AddDomainCommand>("add-domain")
                    .WithDescription("Allow an app to send from a domain")
                    .WithExample(new[] { "app", "add-domain", "mailer", "mg.example.org" });
            });
        });

        return app.RunAsync(args);
    }
}
