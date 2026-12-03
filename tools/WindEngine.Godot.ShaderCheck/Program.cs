using WindEngine.Assets;

if (args is not [var archivePath, var projectEffects, var hostEffects])
{
    Console.Error.WriteLine("WindEngine.Godot.ShaderCheck <Game.content> <project effects> <host effects>");
    return 1;
}

try
{
    using var archive = new ContentArchive(archivePath);
    foreach (var entry in archive.ReadEffects())
    foreach (var technique in entry.Effect.Techniques)
    foreach (var pass in technique.Passes)
    {
        if (pass.Shaders.Count == 0) continue;

        var file = $"{entry.Effect.Name}/{technique.Name}/{pass.Name}.gdshader";
        if (!File.Exists(Path.Combine(projectEffects, file)) && !File.Exists(Path.Combine(hostEffects, file)))
            Console.WriteLine($"Missing Godot shader for WindFX '{entry.Resource}' ({entry.Catalog}, bundle '{entry.Bundle}'). Expected res://WindEngine/Effects/{file}");
    }
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
