using Microsoft.Win32;

if (args.Length == 0 || args.Length % 3 != 0)
{
    return 2;
}

for (var index = 0; index < args.Length; index += 3)
{
    using var key = Registry.CurrentUser.CreateSubKey(args[index]);
    if (key is null)
    {
        return 3;
    }

    var name = args[index + 1] == "(default)" ? "" : args[index + 1];
    key.SetValue(name, args[index + 2], RegistryValueKind.String);
}

return 0;
