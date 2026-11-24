using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace FlockDisplay
{
    /// <summary>
    /// Checkpoint files: a 32-byte header followed by the raw boid buffer.
    /// A file is written under a temporary name and then renamed, so a power loss cannot leave a half-written checkpoint.
    /// </summary>
    public static class Checkpoint
    {
        public const int BoidStride = 32;
        public const int HeaderSize = 32;
        const uint Magic = 0x434B4C46;   // "FLKC"
        const int Version = 1;
        const string Prefix = "checkpoint_";
        const string Extension = ".bin";

        public struct Header
        {
            public uint seed;
            public uint frameIndex;
            public int boidCount;
            public long launchTicksUtc;
        }

        // Application.persistentDataPath is main-thread only, and the writer thread needs this path.
        // The first access is always on the main thread (launch), after which the value is cached.
        static string directory;
        public static string Directory => directory ?? (directory = Path.Combine(Application.persistentDataPath, "checkpoints"));

        public static string PathFor(uint frameIndex) =>
            Path.Combine(Directory, Prefix + frameIndex.ToString("D10", CultureInfo.InvariantCulture) + Extension);

        public static void WriteHeader(Stream stream, in Header h)
        {
            var w = new BinaryWriter(stream);
            w.Write(Magic);
            w.Write(Version);
            w.Write(h.seed);
            w.Write(h.frameIndex);
            w.Write(h.boidCount);
            w.Write(BoidStride);
            w.Write(h.launchTicksUtc);
            w.Flush();
        }

        static bool TryReadHeader(string path, out Header header)
        {
            header = default;
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (fs.Length < HeaderSize) return false;
                    var r = new BinaryReader(fs);
                    if (r.ReadUInt32() != Magic || r.ReadInt32() != Version) return false;
                    header.seed = r.ReadUInt32();
                    header.frameIndex = r.ReadUInt32();
                    header.boidCount = r.ReadInt32();
                    int stride = r.ReadInt32();
                    header.launchTicksUtc = r.ReadInt64();
                    if (stride != BoidStride || header.boidCount <= 0) return false;
                    return fs.Length == HeaderSize + (long)header.boidCount * BoidStride;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        static List<string> ListNewestFirst()
        {
            var files = new List<string>();
            if (System.IO.Directory.Exists(Directory))
                files.AddRange(System.IO.Directory.GetFiles(Directory, Prefix + "*" + Extension));
            files.Sort(StringComparer.Ordinal);   // zero-padded frame index
            files.Reverse();
            return files;
        }

        /// <summary>Finds the newest checkpoint that passes validation.</summary>
        public static bool TryFindLatest(out string path, out Header header)
        {
            foreach (string file in ListNewestFirst())
            {
                if (TryReadHeader(file, out header))
                {
                    path = file;
                    return true;
                }
                Debug.LogWarning("Flock Display: skipping invalid checkpoint " + file);
            }
            path = null;
            header = default;
            return false;
        }

        /// <summary>Reads the boid payload of a validated checkpoint into <paramref name="destination"/>.</summary>
        public static void ReadPayload(string path, NativeArray<byte> destination)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
            {
                fs.Seek(HeaderSize, SeekOrigin.Begin);
                Span<byte> span = destination.AsSpan();
                int total = 0;
                while (total < span.Length)
                {
                    int read = fs.Read(span.Slice(total));
                    if (read <= 0) throw new EndOfStreamException("Checkpoint payload is short: " + path);
                    total += read;
                }
            }
        }

        public static void Prune(int keep)
        {
            List<string> files = ListNewestFirst();
            for (int i = keep; i < files.Count; i++)
            {
                try { File.Delete(files[i]); } catch (Exception) { }
            }
        }

        public static void DeleteAll()
        {
            if (!System.IO.Directory.Exists(Directory)) return;
            foreach (string file in System.IO.Directory.GetFiles(Directory))
            {
                try { File.Delete(file); } catch (Exception) { }
            }
        }
    }

    /// <summary>
    /// Copies the boid buffer to disk without stalling the frame: AsyncGPUReadback into one persistent
    /// native array, then a worker thread writes the file. One checkpoint at a time.
    /// </summary>
    public sealed class CheckpointWriter : IDisposable
    {
        const int Keep = 2;

        NativeArray<byte> data;
        readonly Action<AsyncGPUReadbackRequest> onReadback;
        readonly Action writeAction;
        Checkpoint.Header pending;
        Task writeTask;
        volatile bool busy;
        bool disposed;

        public bool Busy => busy;
        public NativeArray<byte> Data => data;
        public int Written { get; private set; }

        public CheckpointWriter(int boidCount)
        {
            data = new NativeArray<byte>(boidCount * Checkpoint.BoidStride, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            onReadback = OnReadback;
            writeAction = Write;
            System.IO.Directory.CreateDirectory(Checkpoint.Directory);
        }

        public void Request(GraphicsBuffer boids, in Checkpoint.Header header)
        {
            if (busy || disposed) return;
            busy = true;
            pending = header;
            AsyncGPUReadback.RequestIntoNativeArray(ref data, boids, onReadback);
        }

        void OnReadback(AsyncGPUReadbackRequest request)
        {
            if (disposed) { busy = false; return; }
            if (request.hasError)
            {
                Debug.LogError("Flock Display: checkpoint readback failed.");
                busy = false;
                return;
            }
            writeTask = Task.Run(writeAction);
        }

        // Worker thread.
        void Write()
        {
            try
            {
                string path = Checkpoint.PathFor(pending.frameIndex);
                string temp = path + ".tmp";
                using (var fs = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
                {
                    Checkpoint.WriteHeader(fs, pending);
                    fs.Write(data.AsReadOnlySpan());
                    fs.Flush(true);
                }
                if (File.Exists(path)) File.Delete(path);
                File.Move(temp, path);
                Checkpoint.Prune(Keep);
                Written++;
            }
            catch (Exception e)
            {
                Debug.LogError("Flock Display: checkpoint write failed. " + e.Message);
            }
            finally
            {
                busy = false;
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            AsyncGPUReadback.WaitAllRequests();
            try { writeTask?.Wait(); } catch (Exception) { }
            if (data.IsCreated) data.Dispose();
        }
    }
}
