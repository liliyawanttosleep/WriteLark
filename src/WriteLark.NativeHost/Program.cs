using WriteLark.Contracts;
using WriteLark.NativeHost;

// Started by the browser: args[0] is the calling extension's origin. Nothing but frames may go to stdout.
if (args.Length == 0 || args[0] != Brand.ExtensionOrigin)
{
    Console.Error.WriteLine("This program is started by the browser extension.");
    return 2;
}

var relay = new Relay(Console.OpenStandardInput(), Console.OpenStandardOutput(), AppLink.ConnectAsync);
var result = await relay.RunAsync();
// A blocking stdin read may still be pending when the app went away; Exit does not wait for it.
Environment.Exit(result == RelayResult.ProtocolError ? 3 : 0);
return 0;
