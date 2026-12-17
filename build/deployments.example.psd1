# The deployments build.ps1 can deploy to, one entry per environment. Copy this file outside
# the repo, fill it in, and pass its path as -DeploymentsPath. It names servers and Octopus
# projects, which is why the real one is not committed.
#
# An entry's name is what -Environment takes.
@{
    test = @{
        # The Octopus address and API key are the first lines of
        # <SecretsPath>\<SecretsFile>-url.txt and <SecretsPath>\<SecretsFile>-key.txt.
        SecretsFile = 'example-octo'

        # The Octopus space, project, environment and tenant Clip is deployed to.
        Space       = 'Default'
        Project     = 'Clip'
        Environment = 'test'
        Tenant      = 'example'

        # Where the deployed site answers. After a deploy, the script asks the API at
        # https://<HostName>/api/diagnostic/version until it reports the new version.
        HostName    = 'test-clip.example.com'
    }
    live = @{
        SecretsFile = 'example-octo'
        Space       = 'Default'
        Project     = 'Clip'
        Environment = 'live'
        Tenant      = 'example'
        HostName    = 'clip.example.com'
    }
}
