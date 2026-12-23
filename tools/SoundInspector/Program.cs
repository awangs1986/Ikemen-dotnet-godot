using System.Text.Json;
using Ikemen.Core.Audio;

if (args is ["--index-zip", var archive])
{
    try
    {
        SoundBankIndex.Write(archive);
        return 0;
    }
    catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine(error.Message);
        return 1;
    }
}

if (args.Length != 4 || !int.TryParse(args[1], out int group) || !int.TryParse(args[2], out int number))
{
    Console.Error.WriteLine("SoundInspector BANK.snd GROUP NUMBER OUTPUT.wav | --index-zip RELEASE.zip");
    return 2;
}
try
{
    var bank = SoundBank.Load(args[0]);
    foreach (string warning in bank.Warnings) Console.Error.WriteLine(warning);
    var entry = bank.Get(group, number) ?? throw new InvalidDataException($"{args[0]}: no playable sound {group},{number}.");
    using var output = File.Create(args[3]);
    output.Write(entry.Wave.Span);
    Console.WriteLine(JsonSerializer.Serialize(new { group, number, sampleRate = entry.SampleRate, samples = entry.Samples,
        channels = entry.Channels, bitsPerSample = entry.BitsPerSample }));
    return 0;
}
catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
