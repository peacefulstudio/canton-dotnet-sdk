// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

namespace Canton.Ledger.Pqs.Client.Tests;

internal sealed class GeneratedText
{
    private readonly string _prefix;
    private readonly string _unit;
    private readonly long _unitCount;
    private readonly string _suffix;

    public GeneratedText(string prefix, string unit, long unitCount, string suffix)
    {
        _prefix = prefix;
        _unit = unit;
        _unitCount = unitCount;
        _suffix = suffix;
    }

    public long Length => _prefix.Length + _unit.Length * _unitCount + _suffix.Length;

    public long CharactersProduced { get; private set; }

    public Action<long>? AfterRead { get; init; }

    public TextReader OpenReader() => new Reader(this);

    private char CharAt(long index)
    {
        if (index < _prefix.Length)
            return _prefix[(int)index];
        var afterPrefix = index - _prefix.Length;
        var unitsLength = _unit.Length * _unitCount;
        return afterPrefix < unitsLength
            ? _unit[(int)(afterPrefix % _unit.Length)]
            : _suffix[(int)(afterPrefix - unitsLength)];
    }

    private sealed class Reader : TextReader
    {
        private readonly GeneratedText _owner;
        private long _position;

        public Reader(GeneratedText owner) => _owner = owner;

        public override int Read(Span<char> buffer)
        {
            var count = (int)Math.Min(buffer.Length, _owner.Length - _position);
            for (var i = 0; i < count; i++)
                buffer[i] = _owner.CharAt(_position + i);
            _position += count;
            _owner.CharactersProduced += count;
            _owner.AfterRead?.Invoke(_owner.CharactersProduced);
            return count;
        }

        public override int Read(char[] buffer, int index, int count) =>
            Read(buffer.AsSpan(index, count));

        public override ValueTask<int> ReadAsync(Memory<char> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Read(buffer.Span));

        public override Task<int> ReadAsync(char[] buffer, int index, int count) =>
            Task.FromResult(Read(buffer.AsSpan(index, count)));
    }
}
