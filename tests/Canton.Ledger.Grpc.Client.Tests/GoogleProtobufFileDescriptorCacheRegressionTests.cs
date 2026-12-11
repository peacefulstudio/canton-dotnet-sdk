// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using AwesomeAssertions;
using Google.Protobuf;
using Google.Protobuf.Reflection;
using Xunit;

namespace Canton.Ledger.Grpc.Client.Tests;

public class GoogleProtobufFileDescriptorCacheRegressionTests
{
    private const int Rounds = 20;
    private const int FilesPerRound = 1000;

    [Fact]
    public void Concurrent_first_time_descriptor_builds_do_not_corrupt_the_extension_cache()
    {
        var failures = new ConcurrentBag<Exception>();

        for (var round = 0; round < Rounds; round++)
        {
            var namePrefix = Guid.NewGuid().ToString("N");
            var leaves = BuildLeafDescriptors(namePrefix);
            BuildDependentsConcurrently(namePrefix, leaves, failures);
        }

        failures.Should().BeEmpty();
    }

    private static FileDescriptor[] BuildLeafDescriptors(string namePrefix) =>
        Enumerable.Range(0, FilesPerRound)
            .Select(index => Build($"{namePrefix}_leaf_{index}.proto", [DescriptorReflection.Descriptor]))
            .ToArray();

    private static void BuildDependentsConcurrently(
        string namePrefix, FileDescriptor[] leaves, ConcurrentBag<Exception> failures)
    {
        var threadCount = Math.Max(2, Environment.ProcessorCount);
        using var barrier = new Barrier(threadCount);
        var threads = Enumerable.Range(0, threadCount)
            .Select(threadIndex => new Thread(() =>
            {
                barrier.SignalAndWait();
                for (var index = threadIndex; index < leaves.Length; index += threadCount)
                {
                    try
                    {
                        FileDescriptor[] dependencies = [.. new[] { leaves[index], leaves[index / 2] }.Distinct()];
                        Build($"{namePrefix}_dependent_{index}.proto", dependencies);
                    }
                    catch (Exception failure)
                    {
                        failures.Add(failure);
                    }
                }
            }))
            .ToList();

        threads.ForEach(thread => thread.Start());
        threads.ForEach(thread => thread.Join());
    }

    private static FileDescriptor Build(string name, FileDescriptor[] dependencies)
    {
        var proto = new FileDescriptorProto { Name = name };
        proto.Dependency.AddRange(dependencies.Select(dependency => dependency.Name));
        return FileDescriptor.FromGeneratedCode(proto.ToByteArray(), dependencies, new GeneratedClrTypeInfo(null, null, null));
    }
}
