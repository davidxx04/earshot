using Earshot.Core.Update;

// earshot-release keys <private key file>        Creates a pair of keys. Prints the public one, for ReleaseKeys.cs.
// earshot-release sign <file> <private key file>  Writes <file>.sig next to the file.
switch (args)
{
    case ["keys", var keyFile]:
        if (File.Exists(keyFile))
        {
            Console.Error.WriteLine($"{keyFile} already exists. A new key would stop every installed copy from accepting updates.");
            return 1;
        }
        var (privatePem, publicPem) = ReleaseSignature.CreateKeys();
        File.WriteAllText(keyFile, privatePem);
        Console.WriteLine(publicPem);
        return 0;

    case ["sign", var file, var keyFile]:
        string signature;
        using (var data = File.OpenRead(file))
        {
            signature = ReleaseSignature.Sign(data, File.ReadAllText(keyFile));
        }
        using (var data = File.OpenRead(file))
        {
            if (!ReleaseSignature.Verify(data, signature, ReleaseKeys.Trusted))
            {
                Console.Error.WriteLine("The signature does not match any key in ReleaseKeys.cs: installed copies would refuse this version.");
                return 1;
            }
        }
        File.WriteAllText(file + ".sig", signature + "\n");
        Console.WriteLine($"Signed {file}");
        return 0;

    default:
        Console.Error.WriteLine("Usage: earshot-release keys <private key file> | sign <file> <private key file>");
        return 2;
}
