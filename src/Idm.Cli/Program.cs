using Idm.Infrastructure.SingleInstance;

await using var startup = new InstanceStartup();
var decision = await startup.DecideAsync().ConfigureAwait(false);

if (decision.IsPrimary)
{
    return 0;
}

if (!string.IsNullOrWhiteSpace(decision.Message))
{
    Console.Error.WriteLine(decision.Message);
}

return decision.ExitCode ?? 2;
