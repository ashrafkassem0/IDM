using Idm.Cli;

using var shutdown = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    shutdown.Cancel();
};

return await new CliRunner().RunAsync(args, shutdown.Token).ConfigureAwait(false);
