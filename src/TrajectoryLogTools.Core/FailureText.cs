// FailureText.cs - why something failed, in a few words, for a list or a status line
// ("access denied", "file in use", "read-back mismatch", ...). The full message, with the file
// and the step, stays in the exception (and the app log).

using System;
using System.IO;

namespace TrajectoryLogTools.Core
{
    public static class FailureText
    {
        /// <summary>A few words for <paramref name="ex"/>: the first match among it and its inner exceptions.</summary>
        public static string Short(Exception ex)
        {
            if (IsInUse(ex)) return "file in use";
            for (Exception e = ex; e != null; e = e.InnerException)
            {
                if (e is WriteCheckException) return "read-back mismatch";
                if (e is UnauthorizedAccessException) return "access denied";
                if (e is DirectoryNotFoundException) return "folder not found";
                if (e is FileNotFoundException) return "file not found";
                if (e is PathTooLongException) return "path too long";
                if (e is InvalidDataException) return "not a valid log";
                if (e is IOException)
                {
                    switch (WindowsCode(e))
                    {
                        case 5: return "access denied";
                        case 32: case 33: return "file in use";
                        case 2: return "file not found";
                        case 3: return "folder not found";
                        case 39: case 112: return "disk full";
                        case 53: case 64: case 67: case 1231: return "network path not found";
                        case 80: case 183: return "file already exists";
                        case 1224: return "file in use";
                    }
                }
            }
            for (Exception e = ex; e != null; e = e.InnerException) if (e is IOException && e.InnerException == null) return "file error";
            return ex is IOException ? "file error" : "error";
        }

        /// <summary>The file is open in another program (a sharing or lock violation), as opposed to damaged or missing.</summary>
        public static bool IsInUse(Exception ex)
        {
            for (Exception e = ex; e != null; e = e.InnerException)
            {
                if (!(e is IOException) || e is FileNotFoundException || e is DirectoryNotFoundException) continue;
                int code = WindowsCode(e);
                if (code == 32 || code == 33) return true;
                if (e.Message.IndexOf("being used by another process", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        /// <summary>The Windows error code in an exception's HResult (0x8007xxxx), or 0.</summary>
        static int WindowsCode(Exception e)
        {
            int h = e.HResult;
            return (h & 0xFFFF0000) == 0x80070000 ? h & 0xFFFF : 0;
        }
    }
}
