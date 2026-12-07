using System;
using System.Globalization;
using System.IO;
using System.Text;
using _Game.SaveSystem;
using UnityEngine;

internal static class TelevisionLayoutSave
{
    const string Suffix = ".clubdj-tvs";
    const string Header = "ClubDJ-TV-Layout 1";
    const int MaximumBytes = 8192;
    static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    static string SidecarPath(string manifest)
    {
        if (string.IsNullOrWhiteSpace(manifest)) throw new ArgumentException("Missing save manifest path.");
        return (Path.IsPathRooted(manifest) ? manifest : SaveFileHelper.GetFullPath(manifest)) + Suffix;
    }

    public static ClubTelevisions.Placement[] Read(string manifest)
    {
        string path = SidecarPath(manifest);
        if (!File.Exists(path)) return null;
        if (new FileInfo(path).Length > MaximumBytes) throw new InvalidDataException("TV layout is too large.");
        string[] lines = File.ReadAllLines(path);
        if (lines.Length == 1 && lines[0].Trim() == "{}") return null;
        if (lines.Length == 0 || lines[0] != Header || lines.Length - 1 > ClubTelevisions.Limit)
            throw new InvalidDataException("Invalid TV layout header or count.");

        var televisions = new ClubTelevisions.Placement[lines.Length - 1];
        for (int i = 0; i < televisions.Length; i++)
        {
            string[] fields = lines[i + 1].Split('|');
            float x, y, z, yaw;
            if (fields.Length != 5 || !TryReadNumber(fields[1], out x) || !TryReadNumber(fields[2], out y) ||
                !TryReadNumber(fields[3], out z) || !TryReadNumber(fields[4], out yaw))
                throw new InvalidDataException("Invalid TV coordinates.");
            var tv = new ClubTelevisions.Placement
            {
                scene = Encoding.UTF8.GetString(Convert.FromBase64String(fields[0])),
                position = new Vector3(x, y, z),
                yaw = yaw
            };
            if (!tv.Valid()) throw new InvalidDataException("Invalid TV position.");
            televisions[i] = tv;
        }
        return televisions;
    }

    static bool TryReadNumber(string text, out float value)
    {
        return float.TryParse(text, NumberStyles.Float, Culture, out value);
    }

    public static void Write(string manifest, ClubTelevisions.Placement[] televisions)
    {
        string path = SidecarPath(manifest);
        if (televisions == null || televisions.Length == 0)
        {
            File.Delete(path);
            return;
        }
        if (televisions.Length > ClubTelevisions.Limit) throw new InvalidDataException("Too many TV positions.");

        var lines = new string[televisions.Length + 1];
        lines[0] = Header;
        for (int i = 0; i < televisions.Length; i++)
        {
            var tv = televisions[i];
            if (tv == null || !tv.Valid()) throw new InvalidDataException("Invalid TV position.");
            lines[i + 1] = string.Join("|", Convert.ToBase64String(Encoding.UTF8.GetBytes(tv.scene)),
                tv.position.x.ToString("R", Culture), tv.position.y.ToString("R", Culture),
                tv.position.z.ToString("R", Culture), tv.yaw.ToString("R", Culture));
        }

        string pending = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllLines(pending, lines);
            if (File.Exists(path)) File.Replace(pending, path, null);
            else File.Move(pending, path);
        }
        finally
        {
            if (File.Exists(pending)) File.Delete(pending);
        }
    }

    public static void Delete(string manifest)
    {
        if (!string.IsNullOrWhiteSpace(manifest)) File.Delete(SidecarPath(manifest));
    }
}
