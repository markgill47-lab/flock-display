using System;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace FlockDisplay
{
    /// <summary>Plain text log under Application.persistentDataPath. Rotates to flock.1.log at 5 MB.</summary>
    public static class RunLog
    {
        const long MaxBytes = 5L * 1024 * 1024;

        public static string FilePath => Path.Combine(Application.persistentDataPath, "flock.log");

        public static void Line(string message)
        {
            try
            {
                string path = FilePath;
                var info = new FileInfo(path);
                if (info.Exists && info.Length >= MaxBytes)
                {
                    string old = Path.Combine(Application.persistentDataPath, "flock.1.log");
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(path, old);
                }
                File.AppendAllText(path,
                    DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) + " " + message + Environment.NewLine);
            }
            catch (Exception e)
            {
                Debug.LogWarning("Flock Display: could not write the log. " + e.Message);
            }
        }
    }
}
