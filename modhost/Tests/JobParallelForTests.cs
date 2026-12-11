// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Threading;
using Unity.Collections;
using Unity.Jobs;
using Xunit;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2297: an <c>IJobParallelFor</c> runs its indices on worker threads, as the engine does, and <c>PERIAPSIS_JOBS_SERIAL=1</c> runs them in turn
/// on the calling thread. The job writes only its own index, so the parallel result must equal the serial one.
/// </summary>
[Collection("NativeWorld")]
public sealed class JobParallelForTests
{
    private const string Variable = JobParallelRun.SerialEnvironmentVariable;

    private struct Squares : IJobParallelFor
    {
        public NativeArray<long> Output;

        public void Execute(int index) => Output[index] = (long)index * index + 3;
    }

    private struct HitCount : IJobParallelFor
    {
        public NativeArray<int> Hits;

        public void Execute(int index) => Hits[index] += 1;
    }

    private struct ThreadOf : IJobParallelFor
    {
        public NativeArray<int> Threads;

        public void Execute(int index) => Threads[index] = Thread.CurrentThread.ManagedThreadId;
    }

    private struct Fails : IJobParallelFor
    {
        public void Execute(int index)
        {
            if (index == 5)
                throw new InvalidOperationException("index five");
        }
    }

    /// <summary>Runs <paramref name="body"/> with the serial variable set to <paramref name="value"/> (null removes it), and restores the old value after.</summary>
    private static T WithSerialVariable<T>(string? value, Func<T> body)
    {
        var before = Environment.GetEnvironmentVariable(Variable);
        try
        {
            Environment.SetEnvironmentVariable(Variable, value);
            return body();
        }
        finally
        {
            Environment.SetEnvironmentVariable(Variable, before);
        }
    }

    private static void WithSerialVariable(string? value, Action body) =>
        WithSerialVariable<bool>(value, () =>
        {
            body();
            return true;
        });

    private static long[] RunSquares(int length, int batch)
    {
        var output = new NativeArray<long>(length, Allocator.Temp);
        new Squares { Output = output }.Schedule(length, batch).Complete();
        return output.ToArray();
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(7, 0)]
    [InlineData(10000, 0)]
    [InlineData(10000, 1)]
    [InlineData(10000, 64)]
    [InlineData(10000, 4096)]
    public void Parallel_result_equals_the_serial_result(int length, int batch)
    {
        var parallel = WithSerialVariable(null, () => RunSquares(length, batch));
        var serial = WithSerialVariable("1", () => RunSquares(length, batch));

        Assert.Equal(length, parallel.Length);
        Assert.Equal(serial, parallel);
        for (var i = 0; i < length; i++)
            Assert.Equal((long)i * i + 3, parallel[i]);
    }

    [Theory]
    [InlineData(null, 2000, 0)]
    [InlineData(null, 2000, 33)]
    [InlineData("1", 2000, 0)]
    [InlineData("1", 2000, 33)]
    public void Every_index_runs_exactly_once(string? serialValue, int length, int batch)
    {
        WithSerialVariable(serialValue, () =>
        {
            var hits = new NativeArray<int>(length, Allocator.Temp);
            new HitCount { Hits = hits }.Schedule(length, batch).Complete();
            var all = hits.ToArray();
            for (var i = 0; i < length; i++)
                Assert.Equal(1, all[i]);
        });
    }

    [Fact]
    public void Serial_fallback_runs_every_index_on_the_calling_thread()
    {
        WithSerialVariable("1", () =>
        {
            var threads = new NativeArray<int>(500, Allocator.Temp);
            new ThreadOf { Threads = threads }.Schedule(500, 0).Complete();
            var caller = Thread.CurrentThread.ManagedThreadId;
            foreach (var id in threads.ToArray())
                Assert.Equal(caller, id);
        });
    }

    [Fact]
    public void Serial_variable_other_than_one_keeps_the_parallel_run()
    {
        WithSerialVariable("0", () => Assert.False(JobParallelRun.Serial));
        WithSerialVariable("1", () => Assert.True(JobParallelRun.Serial));
        WithSerialVariable(null, () => Assert.False(JobParallelRun.Serial));
    }

    [Fact]
    public void A_job_exception_reaches_the_caller_with_its_own_type()
    {
        foreach (var serialValue in new string?[] { null, "1" })
        {
            WithSerialVariable(serialValue, () =>
            {
                var ex = Assert.Throws<InvalidOperationException>(() => new Fails().Schedule(100, 0));
                Assert.Equal("index five", ex.Message);
            });
        }
    }

    [Fact]
    public void An_empty_job_runs_nothing_and_returns_a_complete_handle()
    {
        var handle = new Squares { Output = new NativeArray<long>(0, Allocator.Temp) }.Schedule(0, 0);
        handle.Complete();
        Assert.True(handle.IsCompleted);
    }
}
