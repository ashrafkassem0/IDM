using Idm.Host;

var input = Console.OpenStandardInput();
var output = Console.OpenStandardOutput();
await new NativeHost().RunAsync(input, output).ConfigureAwait(false);
