using System;
using System.Collections.Generic;
using Godot;

namespace DeadRecon.UI;

/// <summary>
/// The game's save files in user:// (%APPDATA%\DeadRecon), all in one place. New game archives them first
/// (user://backups/&lt;date&gt;/), so starting over can always be undone by copying them back. Settings are not a save:
/// they stay.
/// </summary>
public static class Saves
{
    /// <summary>Everything a game remembers: your camp and squad, your kit, the valley, the map you've seen, the
    /// operation in progress. (Old villages.json is still archived: the valley imported it once.)</summary>
    public static readonly string[] Files = { "base.json", "kit.json", "region.json", "villages.json", "map_seen.json", "operation.json" };

    /// <summary>Is there a game to carry on?</summary>
    public static bool Exist()
    {
        foreach (var f in new[] { "base.json", "kit.json", "region.json" }) if (FileAccess.FileExists("user://" + f)) return true;
        return false;
    }

    /// <summary>Copy every save file into user://backups/&lt;stamp&gt;/; returns that folder (null if nothing to keep).</summary>
    public static string? Backup()
    {
        var present = new List<string>();
        foreach (var f in Files) if (FileAccess.FileExists("user://" + f)) present.Add(f);
        if (present.Count == 0) return null;
        string stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
        string dir = $"user://backups/{stamp}";
        DirAccess.MakeDirRecursiveAbsolute(dir);
        foreach (var f in present)
        {
            var err = DirAccess.CopyAbsolute("user://" + f, $"{dir}/{f}");
            if (err != Error.Ok) { GD.PushWarning($"Couldn't back up {f}: {err}"); return null; }
        }
        GD.Print($"[saves] backed up {present.Count} files to {ProjectSettings.GlobalizePath(dir)}");
        return dir;
    }

    /// <summary>Start over: back everything up, then remove the save files and forget what's loaded. Refuses (returns
    /// false) if the backup failed, so nothing is ever lost.</summary>
    public static bool NewGame()
    {
        if (Exist() && Backup() == null) return false;
        foreach (var f in Files)
            if (FileAccess.FileExists("user://" + f)) DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath("user://" + f));
        DeadRecon.Base.HomeBase.TestReset();
        DeadRecon.Base.Chatter.Log.Clear();
        GD.Print("[saves] new game");
        return true;
    }
}
