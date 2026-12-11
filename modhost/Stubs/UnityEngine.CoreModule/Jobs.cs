// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

// Plan 1634: the engine's job and native-collection names a mod DLL binds to (SystemHeat schedules transform jobs and batched ray casts: modsigs). The
// names, kinds (value types) and signatures are the public script reference's. There is no job system here: a scheduled job runs at once and its handle
// is already complete [P: the documented results are the same, only the timing differs]. Plan 2297: an indexed job (IJobParallelFor) runs its indices
// on worker threads (JobParallelRun), as the engine's do, and the call returns when they are all done.
namespace Unity.Collections
{
    /// <summary>Which allocator backs a native collection (kept; a managed array backs every one). Values [P].</summary>
    public enum Allocator
    {
        Invalid = 0,
        None = 1,
        Temp = 2,
        TempJob = 3,
        Persistent = 4,
    }

    /// <summary>Whether new memory is cleared (a managed array always is).</summary>
    public enum NativeArrayOptions
    {
        UninitializedMemory = 0,
        ClearMemory = 1,
    }

    /// <summary>
    /// A fixed-length array of values. Backed by a managed array, or (plan 1884) by memory the caller pinned: <see cref="Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.ConvertExistingDataToNativeArray{T}"/>
    /// makes one over a fixed pointer, and its reads and writes go to the caller's memory, as the engine's do (Kopernicus's biome map job writes its output
    /// that way while the array stays pinned).
    /// </summary>
    public struct NativeArray<T> : IDisposable where T : struct
    {
        private T[] _items;
        private IntPtr _pointer;
        private int _length;

        public NativeArray(int length, Allocator allocator, NativeArrayOptions options = NativeArrayOptions.ClearMemory) => _items = new T[length];

        public NativeArray(T[] array, Allocator allocator) => _items = (T[])array.Clone();

        /// <summary>Plan 1884: the pointer-backed form, made by <c>NativeArrayUnsafeUtility.ConvertExistingDataToNativeArray</c>. The memory is the caller's.</summary>
        internal static unsafe NativeArray<T> FromPointer(void* pointer, int length) => new NativeArray<T> { _pointer = (IntPtr)pointer, _length = length };

        public bool IsCreated => _items != null || _pointer != IntPtr.Zero;

        public int Length => _pointer != IntPtr.Zero ? _length : _items?.Length ?? 0;

        public T this[int index]
        {
            get => _pointer != IntPtr.Zero ? Element(index) : _items[index];
            set
            {
                if (_pointer != IntPtr.Zero)
                    Element(index) = value;
                else
                    _items[index] = value;
            }
        }

        /// <summary>Plan 1884: a reference to one element of the caller's memory (bounds checked like an array).</summary>
        private unsafe ref T Element(int index)
        {
            if ((uint)index >= (uint)_length)
                throw new IndexOutOfRangeException();
            return ref Unsafe.Add(ref Unsafe.AsRef<T>((void*)_pointer), index);
        }

        /// <summary>Releases the managed array. A pointer-backed array's memory belongs to the caller and is left alone.</summary>
        public void Dispose()
        {
            _items = null;
            _pointer = IntPtr.Zero;
            _length = 0;
        }

        /// <summary>Plan 1884: the job system's form of Dispose; the job has finished (no job system here), so it returns a complete handle.</summary>
        public Unity.Jobs.JobHandle Dispose(Unity.Jobs.JobHandle dependsOn)
        {
            Dispose();
            return default;
        }

        public T[] ToArray()
        {
            var copy = new T[Length];
            for (var i = 0; i < copy.Length; i++)
                copy[i] = this[i];
            return copy;
        }

        /// <summary>Plan 1648: a range of the array (a copy here [H: writes to it do not reach this array]).</summary>
        public NativeArray<T> GetSubArray(int start, int length)
        {
            var sub = new T[length];
            for (var i = 0; i < length; i++)
                sub[i] = this[start + i];
            return new NativeArray<T> { _items = sub };
        }

        /// <summary>Plan 1884: copies every element of <paramref name="source"/> into this array (the same length here).</summary>
        public void CopyFrom(NativeArray<T> source)
        {
            for (var i = 0; i < Length; i++)
                this[i] = source[i];
        }

        public static void Copy(NativeArray<T> src, NativeArray<T> dst, int length)
        {
            for (var i = 0; i < length; i++)
                dst[i] = src[i];
        }

        /// <summary>
        /// Plan 1919: the address of the first element (the engine's <c>GetUnsafeBufferPointerWithoutChecks</c>). A pointer-backed array returns its own
        /// memory; a managed-backed one returns the address of its array, pinned for as long as the array lives (<see cref="PinnedArrays"/>). The
        /// pointer is for blittable element types, as the engine's is.
        /// </summary>
        internal unsafe void* BufferPointer()
        {
            if (_pointer != IntPtr.Zero)
                return (void*)_pointer;
            return _items is null ? null : PinnedArrays.Address(_items);
        }
    }

    /// <summary>
    /// Plan 1919: a managed array's address for a native array's buffer pointer. The array is pinned with a GC handle that is freed when the array is
    /// collected (a finalizer on the table's value), so a caller's pointer stays valid while the array is alive, as the engine's native memory does.
    /// </summary>
    internal static class PinnedArrays
    {
        private sealed class Pin
        {
            public GCHandle Handle;

            ~Pin()
            {
                if (Handle.IsAllocated)
                    Handle.Free();
            }
        }

        private static readonly ConditionalWeakTable<Array, Pin> Pins = new();

        // Plan 2297: a parallel job asks for an address from several worker threads at once. The table's factory can run on two threads for one array,
        // so the lock makes the first pin the only one made (a losing pin is freed by its finalizer; the lock keeps that from happening at all).
        private static readonly object Gate = new();

        public static unsafe void* Address(Array array)
        {
            Pin pin;
            lock (Gate)
                pin = Pins.GetValue(array, a => new Pin { Handle = GCHandle.Alloc(a, GCHandleType.Pinned) });
            return (void*)pin.Handle.AddrOfPinnedObject();
        }
    }

}

namespace Unity.Jobs
{
    /// <summary>
    /// Plan 2297: runs an <c>IJobParallelFor</c>'s indices on worker threads, as the engine does. The job struct is copied once when it is scheduled,
    /// and every worker calls <c>Execute</c> on that one copy (the engine calls through one pointer to the job), so a field the job writes is shared,
    /// as it is in the engine. The call returns when every index has run, so the handle the caller gets is complete, as before.
    /// <c>PERIAPSIS_JOBS_SERIAL=1</c> runs the indices in turn on the calling thread (diagnosis; the stand-in's behaviour before plan 2297).
    /// </summary>
    public static class JobParallelRun
    {
        public const string SerialEnvironmentVariable = "PERIAPSIS_JOBS_SERIAL";

        /// <summary>Whether the indices run in turn on the calling thread. Read at each schedule, so a test can set it.</summary>
        public static bool Serial => string.Equals(Environment.GetEnvironmentVariable(SerialEnvironmentVariable), "1", StringComparison.Ordinal);

        public static void Run<T>(T jobData, int arrayLength, int innerloopBatchCount) where T : struct, IJobParallelFor
        {
            if (arrayLength <= 0)
                return;
            if (Serial)
            {
                for (var i = 0; i < arrayLength; i++)
                    jobData.Execute(i);
                return;
            }
            try
            {
                if (innerloopBatchCount > 1)
                {
                    // Unity's innerloopBatchCount: a worker takes this many consecutive indices at a time.
                    var batch = innerloopBatchCount;
                    var batches = (arrayLength + batch - 1) / batch;
                    Parallel.For(0, batches, b =>
                    {
                        var start = b * batch;
                        var end = (int)Math.Min(arrayLength, (long)start + batch);
                        for (var i = start; i < end; i++)
                            jobData.Execute(i);
                    });
                }
                else
                    Parallel.For(0, arrayLength, i => jobData.Execute(i));
            }
            catch (AggregateException e)
            {
                // A serial run throws the job's own exception, and mods catch by type: rethrow the first one as it was thrown.
                ExceptionDispatchInfo.Capture(e.InnerExceptions[0]).Throw();
            }
        }
    }
}

namespace Unity.Collections
{
    /// <summary>Plan 1884: the job system's marker on a native container's field (read by the mod's type scan; nothing deallocates here).</summary>
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class DeallocateOnJobCompletionAttribute : Attribute
    {
    }
}

namespace Unity.Collections.LowLevel.Unsafe
{
    /// <summary>
    /// Plan 1884: the unsafe entry points of the native collections. Kopernicus's biome map converts a pinned managed array (the texture's pixels, its
    /// output) to a native array over the pinned address; the stand-in's array reads and writes that same memory, so the job's output lands in the
    /// managed array the caller keeps (the pin lasts until the job completes, as the caller's own code does).
    /// </summary>
    public static class NativeArrayUnsafeUtility
    {
        public static unsafe NativeArray<T> ConvertExistingDataToNativeArray<T>(void* dataPointer, int length, Allocator allocator) where T : struct
            => NativeArray<T>.FromPointer(dataPointer, length);

        /// <summary>
        /// Plan 1919: the address of a native array's first element, which Kopernicus's texture loader (KSPTextureLoader's <c>LargeNativeArray</c>, read
        /// when a map file loads) takes to copy the pixels out. Without it each on-demand map failed with a missing-method exception.
        /// </summary>
        public static unsafe void* GetUnsafeBufferPointerWithoutChecks<T>(NativeArray<T> nativeArray) where T : struct
            => nativeArray.BufferPointer();

        /// <summary>Plan 1919: the same address as <see cref="GetUnsafeBufferPointerWithoutChecks{T}"/> (the mod's own copy path asks for either).</summary>
        public static unsafe void* GetUnsafePtr<T>(NativeArray<T> nativeArray) where T : struct
            => nativeArray.BufferPointer();
    }

    /// <summary>
    /// Plan 1919: the unsafe helpers KSPTextureLoader's large-array copy calls (the mod's IL names <c>UnsafeUtility.SizeOf&lt;T&gt;</c>,
    /// <c>IsUnmanaged&lt;T&gt;</c> and <c>MemCpy(void*, void*, long)</c>, scope <c>UnityEngine.CoreModule</c>). Without them a map's load threw a
    /// <c>TypeLoadException</c>. The engine's copy is a byte copy of blittable memory, as <see cref="Buffer.MemoryCopy"/> is.
    /// </summary>
    public static class UnsafeUtility
    {
        public static int SizeOf<T>() where T : struct => System.Runtime.CompilerServices.Unsafe.SizeOf<T>();

        public static bool IsUnmanaged<T>() where T : struct => !RuntimeHelpers.IsReferenceOrContainsReferences<T>();

        public static unsafe void MemCpy(void* destination, void* source, long size) => Buffer.MemoryCopy(source, destination, size, size);

        public static unsafe void MemClear(void* destination, long size) => System.Runtime.CompilerServices.Unsafe.InitBlockUnaligned(destination, 0, (uint)size);

        /// <summary>The engine's alignment of a type, approximated by its size (up to 8) [H: a struct's alignment is its largest member's].</summary>
        public static int AlignOf<T>() where T : struct
        {
            var size = SizeOf<T>();
            return size >= 8 ? 8 : size >= 4 ? 4 : size >= 2 ? 2 : 1;
        }

        public static unsafe void* AddressOf<T>(ref T value) where T : struct => System.Runtime.CompilerServices.Unsafe.AsPointer(ref value);

        public static bool IsUnmanaged(Type type)
        {
            if (type.IsPrimitive || type.IsPointer || type.IsEnum)
                return true;
            return type.IsValueType && !type.IsGenericType && System.Linq.Enumerable.All(type.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic), f => IsUnmanaged(f.FieldType));
        }

        public static unsafe void* Malloc(long size, int alignment, Allocator allocator) => (void*)Marshal.AllocHGlobal((IntPtr)size);

        public static unsafe void Free(void* pointer, Allocator allocator) => Marshal.FreeHGlobal((IntPtr)pointer);

        /// <summary>The job system's GC-handle release (no job system here, and nothing pins a managed array past its owner): no-op.</summary>
        public static void ReleaseGCObject(ulong gcHandle)
        {
        }
    }
}

namespace Unity.Jobs
{
    /// <summary>A scheduled job's handle: every job here has already run.</summary>
    public struct JobHandle
    {
        public bool IsCompleted => true;

        public void Complete()
        {
        }

        public static void ScheduleBatchedJobs()
        {
        }
    }
}

namespace Unity.Jobs
{
    /// <summary>
    /// Plan 1884: a single job scheduled with <c>Schedule(JobHandle)</c> (Kopernicus's biome map compiles its colour map with one). It runs at once, on
    /// the calling thread, like the indexed form; the job struct is copied, so only what the job writes through its native arrays reaches the caller.
    /// </summary>
    public static class IJobExtensions
    {
        public static JobHandle Schedule<T>(this T jobData, JobHandle dependsOn = default) where T : struct, IJob
        {
            jobData.Execute();
            return default;
        }
    }
}

namespace UnityEngine.Jobs
{
    /// <summary>A transform as a job sees it (reads and writes go to the transform).</summary>
    public struct TransformAccess
    {
        private readonly Transform _t;

        internal TransformAccess(Transform t) => _t = t;

        public Vector3 position
        {
            get => _t != null ? _t.position : Vector3.zero;
            set
            {
                if (_t != null)
                    _t.position = value;
            }
        }

        public Quaternion rotation
        {
            get => _t != null ? _t.rotation : Quaternion.identity;
            set
            {
                if (_t != null)
                    _t.rotation = value;
            }
        }

        public Vector3 localPosition
        {
            get => _t != null ? _t.localPosition : Vector3.zero;
            set
            {
                if (_t != null)
                    _t.localPosition = value;
            }
        }

        public Quaternion localRotation
        {
            get => _t != null ? _t.localRotation : Quaternion.identity;
            set
            {
                if (_t != null)
                    _t.localRotation = value;
            }
        }
    }

    /// <summary>The transforms a transform job runs over. A value type that shares its list between copies, as the engine's handle does.</summary>
    public struct TransformAccessArray : IDisposable
    {
        private List<Transform> _list;

        public TransformAccessArray(int capacity, int desiredJobCount = -1) => _list = new List<Transform>(capacity);

        public TransformAccessArray(Transform[] transforms, int desiredJobCount = -1) => _list = new List<Transform>(transforms);

        public bool isCreated => _list != null;

        public int length => _list?.Count ?? 0;

        public int capacity
        {
            get => _list?.Capacity ?? 0;
            set => _list.Capacity = value;
        }

        public Transform this[int index]
        {
            get => _list[index];
            set => _list[index] = value;
        }

        public void Add(Transform transform) => _list.Add(transform);

        public void RemoveAtSwapBack(int index)
        {
            var last = _list.Count - 1;
            _list[index] = _list[last];
            _list.RemoveAt(last);
        }

        public void Dispose() => _list = null;

        internal Transform At(int i) => _list[i];
    }

    /// <summary>A job run once per transform of an array.</summary>
    public interface IJobParallelForTransform
    {
        void Execute(int index, TransformAccess transform);
    }

    /// <summary>Schedules a transform job: it runs now, over every transform in order.</summary>
    public static class IJobParallelForTransformExtensions
    {
        public static Unity.Jobs.JobHandle Schedule<T>(this T jobData, TransformAccessArray transforms, Unity.Jobs.JobHandle dependsOn = default)
            where T : struct, IJobParallelForTransform
        {
            for (var i = 0; i < transforms.length; i++)
                jobData.Execute(i, new TransformAccess(transforms.At(i)));
            return default;
        }
    }
}

namespace UnityEngine
{
    /// <summary>Plan 1634 (SystemHeat): a behaviour's place in the update order (kept; the stand-in runtime updates in creation order [H]).</summary>
    [AttributeUsage(AttributeTargets.Class)]
    public class DefaultExecutionOrder : Attribute
    {
        public DefaultExecutionOrder(int order) => this.order = order;

        public int order { get; }
    }
}
