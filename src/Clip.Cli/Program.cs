using Clip.Cli.Clients;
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

            config.AddBranch("client", client =>
            {
                client.SetDescription("Manage the applications allowed to send through Clip");

                client.AddCommand<AddClientCommand>("add")
                    .WithDescription("Register a calling application")
                    .WithExample(new[] { "client", "add", "mailer", "--name", "Example Mailer" });

                client.AddCommand<AddKeyCommand>("add-key")
                    .WithDescription("Issue a key for a client. The key is shown once")
                    .WithExample(new[] { "client", "add-key", "mailer", "--label", "web-01" });

                client.AddCommand<RevokeKeyCommand>("revoke-key")
                    .WithDescription("Revoke a key by its prefix")
                    .WithExample(new[] { "client", "revoke-key", "0a1b2c3d4e5f" });

                client.AddCommand<AddDomainCommand>("add-domain")
                    .WithDescription("Allow a client to send from a domain")
                    .WithExample(new[] { "client", "add-domain", "mailer", "mg.example.org" });
            });
        });

        return app.RunAsync(args);
    }
}
