using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace MouseSar.Update;

/// <summary>Puts the files of a new version in the place of the old ones. All of them, or none.</summary>
public static class Swap
{
    /// <summary>
    /// Moves everything in <paramref name="fresh"/> to where it belongs in <paramref name="program"/>, and what was there to
    /// <paramref name="old"/>. All three are on one drive, so that every move is only another name.
    /// </summary>
    /// <exception cref="IOException">It did not work, and all is as it was. So with <see cref="UnauthorizedAccessException"/>.</exception>
    public static void Into(string program, string fresh, string old)
    {
        var done = new Stack<(string From, string To)>();
        try
        {
            foreach (var file in Directory.GetFiles(fresh, "*", SearchOption.AllDirectories))
            {
                var name = file.Substring(fresh.Length + 1);
                var place = Path.Combine(program, name);
                if (File.Exists(place)) Move(place, Path.Combine(old, name), done);
                Move(file, place, done);
            }
        }
        catch
        {
            while (done.Count > 0)
            {
                var (from, to) = done.Pop();
                File.Move(to, from);
            }
            throw;
        }
    }

    private static void Move(string from, string to, Stack<(string, string)> done)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        for (var tries = 0; ; tries++)
        {
            try
            {
                File.Move(from, to);
                break;
            }
            // A virus scanner looks at new files, and at those of a program that has just ended.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (tries == 10) throw new IOException($"{Path.GetFileName(to)}：{e.Message}", e);
                Thread.Sleep(200);
            }
        }
        done.Push((from, to));
    }
}
