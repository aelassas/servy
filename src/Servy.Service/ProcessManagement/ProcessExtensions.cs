using Servy.Core.Config;
using Servy.Core.Logging;
using Servy.Core.Native;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;

namespace Servy.Service.ProcessManagement
{
    /// <summary>
    /// Process helpers for the service wrapper (Servy.Service): a display formatter, and Toolhelp32-based enumeration of
    /// a process's children and descendants with PID-reuse validation.
    /// </summary>
    public static class ProcessExtensions
    {
        /// <summary>
        /// Formats the process as "ProcessName (Id)" for log messages.
        /// </summary>
        /// <param name="process">The process to describe.</param>
        /// <returns>
        /// "ProcessName (Id)"; "(PID Id)" when the name cannot be read (the process has exited or access is
        /// denied); "(Exited Process)" or "(Inaccessible Process)" when the ID cannot be read either. Never throws
        /// for those two causes.
        /// </returns>
        public static string Format(this Process process)
        {
            try
            {
                return $"{process.ProcessName} ({process.Id})";
            }
            catch (InvalidOperationException)
            {
                try { return $"(PID {process.Id})"; } catch { return "(Exited Process)"; }
            }
            catch (Win32Exception)
            {
                try { return $"(PID {process.Id})"; } catch { return "(Inaccessible Process)"; }
            }
        }

        /// <summary>
        /// Retrieves all active child processes for a given parent process using the native Toolhelp32 API.
        /// </summary>
        /// <param name="parentPid">The Process ID of the parent.</param>
        /// <param name="parentStartTime">
        /// The <see cref="DateTime"/> the parent process started. Used to validate
        /// that a child truly belongs to the current parent instance and not a
        /// recycled PID from a previous process.
        /// </param>
        /// <returns>
        /// A <see cref="List{Process}"/> containing the child processes.
        /// <br/><strong>Note:</strong> The caller assumes ownership of these objects and
        /// must call <c>Dispose()</c> on each to prevent native handle leaks.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="parentPid"/> is not positive.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="parentStartTime"/> is <see cref="DateTime.MinValue"/>, so PID reuse cannot be validated.
        /// </exception>
        /// <exception cref="Win32Exception">
        /// Thrown when the underlying Toolhelp32 snapshot cannot be created; see <see cref="Toolhelp32Snapshot.BuildSnapshotAndChildMap"/>.
        /// </exception>
        public static List<Process> GetChildren(int parentPid, DateTime parentStartTime)
        {
            var children = new List<Process>();

            if (parentPid <= 0)
                throw new ArgumentOutOfRangeException(nameof(parentPid), parentPid, "A positive PID is required to enumerate descendants.");
            if (parentStartTime == DateTime.MinValue)
                throw new ArgumentException("A real parent start time is required for PID-reuse validation.", nameof(parentStartTime));

            // 1. ONE snapshot, build parent->children map (centralized)
            var (_, byParent) = Toolhelp32Snapshot.BuildSnapshotAndChildMap();

            // Anchor for PID-reuse detection. Any legitimate child MUST exist before this timestamp.
            var snapshotTime = DateTime.UtcNow;

            // 2. Retrieve verified direct children
            if (byParent.TryGetValue(parentPid, out var childrenPids))
            {
                foreach (int childPid in childrenPids)
                {
                    Process validChild = TryResolveValidChild(childPid, parentStartTime, snapshotTime);
                    if (validChild != null)
                    {
                        children.Add(validChild);
                    }
                }
            }

            return children;
        }

        /// <summary>
        /// Recursively retrieves all descendants (children, grandchildren, etc.) of a given parent process.
        /// </summary>
        /// <param name="parentPid">The Process ID of the parent.</param>
        /// <param name="parentStartTime">The start time of the parent for PID reuse validation.</param>
        /// <returns>
        /// A flattened <see cref="List{Process}"/> containing the entire descendant tree.
        /// <br/><strong>Note:</strong> The caller assumes full ownership of ALL returned objects and
        /// must call <c>Dispose()</c> on each to prevent native handle leaks.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="parentPid"/> is not positive.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="parentStartTime"/> is <see cref="DateTime.MinValue"/>, so PID reuse cannot be validated.
        /// </exception>
        /// <exception cref="Win32Exception">
        /// Thrown when the underlying Toolhelp32 snapshot cannot be created; see <see cref="Toolhelp32Snapshot.BuildSnapshotAndChildMap"/>.
        /// </exception>
        public static List<Process> GetAllDescendants(int parentPid, DateTime parentStartTime)
        {
            if (parentPid <= 0)
                throw new ArgumentOutOfRangeException(nameof(parentPid), parentPid, "A positive PID is required to enumerate descendants.");
            if (parentStartTime == DateTime.MinValue)
                throw new ArgumentException("A real parent start time is required for PID-reuse validation.", nameof(parentStartTime));

            // 1. ONE snapshot, build parent->children map
            var (_, byParent) = Toolhelp32Snapshot.BuildSnapshotAndChildMap();

            return GetAllDescendants(parentPid, parentStartTime, byParent, TryResolveValidChild);
        }

        /// <summary>
        /// The BFS half of <see cref="GetAllDescendants(int, DateTime)"/>, with the snapshot map and the
        /// per-node resolver supplied by the caller so the walk can be driven over a synthetic tree.
        /// </summary>
        /// <param name="parentPid">The Process ID of the parent to start the walk from.</param>
        /// <param name="parentStartTime">The start time of the parent for PID reuse validation.</param>
        /// <param name="byParent">The parent PID to child PIDs map to walk.</param>
        /// <param name="resolveChild">
        /// Resolver invoked as <c>(childPid, parentStartTime, snapshotTime)</c>; returns the validated
        /// <see cref="Process"/> or <c>null</c> when the node cannot be resolved.
        /// </param>
        /// <returns>
        /// A flattened <see cref="List{Process}"/> containing the entire descendant tree.
        /// <br/><strong>Note:</strong> The caller assumes full ownership of ALL returned objects and
        /// must call <c>Dispose()</c> on each to prevent native handle leaks.
        /// </returns>
        internal static List<Process> GetAllDescendants(int parentPid, DateTime parentStartTime, Dictionary<int, List<int>> byParent, Func<int, DateTime, DateTime, Process> resolveChild)
        {
            var allDescendants = new List<Process>();

            // Anchor for PID-reuse detection. Any legitimate child MUST exist before this timestamp.
            var snapshotTime = DateTime.UtcNow;

            // 2. BFS over the map, materialize Process objects only for verified descendants
            var queue = new Queue<(int Pid, DateTime StartTime)>();
            var visited = new HashSet<int>(); // Cycle protection

            queue.Enqueue((parentPid, parentStartTime));
            visited.Add(parentPid);

            while (queue.Count > 0)
            {
                var current = queue.Dequeue();

                // If this PID has no children in the snapshot map, continue to the next
                if (!byParent.TryGetValue(current.Pid, out var childrenPids))
                    continue;

                // Only process the child if we haven't seen it before to short-circuit cycles
                foreach (int childPid in childrenPids)
                {
                    if (!visited.Add(childPid)) continue; // already seen -> cycle guard

                    Process validChild = resolveChild(childPid, current.StartTime, snapshotTime);
                    if (validChild != null)
                    {
                        allDescendants.Add(validChild);

                        // Queue the validated child for the next level of BFS
                        queue.Enqueue((childPid, validChild.StartTime));
                    }
                    else if (byParent.ContainsKey(childPid))
                    {
                        // The node itself could not be resolved (exited between snapshot and lookup, access
                        // denied, or rejected as a PID reuse) but the snapshot still holds its subtree.
                        // Keep walking with the parent's start time so grandchildren are not silently dropped.
                        queue.Enqueue((childPid, current.StartTime));
                    }
                }
            }

            return allDescendants;
        }

        /// <summary>
        /// Attempts to securely resolve a child process by PID, applying strict lifetime validation
        /// to ensure the PID hasn't been recycled by an unrelated process.
        /// </summary>
        /// <param name="childPid">The process ID of the candidate child.</param>
        /// <param name="parentStartTime">The start time of the parent process at the current depth.</param>
        /// <param name="snapshotTime">The UTC timestamp of when the system process snapshot was taken.</param>
        /// <returns>A valid <see cref="Process"/> instance if validation passes; otherwise, <c>null</c>.</returns>
        private static Process TryResolveValidChild(int childPid, DateTime parentStartTime, DateTime snapshotTime)
        {
            Process child = null;
            try
            {
                child = Process.GetProcessById(childPid);
                var startUtc = child.StartTime.ToUniversalTime();

                // Legitimate child must:
                //    (a) have started no earlier than the current parent level, AND
                //    (b) have started no later than when we observed it in the snapshot.
                bool startedAfterParent = startUtc >= parentStartTime.ToUniversalTime().AddSeconds(-AppConfig.PidReuseToleranceSeconds);
                bool startedBeforeSnapshot = startUtc <= snapshotTime.AddSeconds(AppConfig.PidReuseToleranceSeconds);

                if (startedAfterParent && startedBeforeSnapshot)
                {
                    var validChild = child;
                    child = null; // ownership transferred safely to the caller
                    return validChild;
                }
            }
            catch (ArgumentException) { /* PID gone, expected */ }
            catch (Win32Exception) { /* Access denied, expected */ }
            catch (Exception ex)
            {
                Logger.Debug($"Unexpected error while resolving child PID {childPid}: {ex.Message}");
            }
            finally
            {
                // Disposes the handle if validation fails, the PID was rejected, or an exception occurred.
                child?.Dispose();
            }

            return null;
        }
    }
}
