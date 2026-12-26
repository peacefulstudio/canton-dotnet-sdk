// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Collections;
using System.Data.Common;

namespace Canton.Ledger.Pqs.Client.Tests;

internal sealed class StreamedPayloadDataReader : DbDataReader
{
    private readonly IReadOnlyList<(GeneratedText ContractId, GeneratedText Payload)> _rows;

    public StreamedPayloadDataReader(string contractId, GeneratedText payload)
        : this([(new GeneratedText(contractId, "x", 0, ""), payload)])
    {
    }

    public StreamedPayloadDataReader(IReadOnlyList<(GeneratedText ContractId, GeneratedText Payload)> rows) =>
        _rows = rows;

    public int RowsRead { get; private set; }

    public int ContractIdMaterializations { get; private set; }

    public int PayloadMaterializations { get; private set; }

    public override int FieldCount => 2;

    public override bool HasRows => true;

    public override bool IsClosed => false;

    public override int Depth => 0;

    public override int RecordsAffected => -1;

    public override object this[int ordinal] => throw new NotSupportedException();

    public override object this[string name] => throw new NotSupportedException();

    public override bool Read()
    {
        if (RowsRead == _rows.Count)
            return false;
        RowsRead++;
        return true;
    }

    public override string GetString(int ordinal)
    {
        if (ordinal == 0)
            ContractIdMaterializations++;
        else
            PayloadMaterializations++;
        throw new InvalidOperationException("a column was requested as a whole string");
    }

    public override TextReader GetTextReader(int ordinal) =>
        ordinal switch
        {
            0 => _rows[RowsRead - 1].ContractId.OpenReader(),
            1 => _rows[RowsRead - 1].Payload.OpenReader(),
            _ => throw new NotSupportedException(),
        };

    public override bool IsDBNull(int ordinal) => false;

    public override bool NextResult() => false;

    public override bool GetBoolean(int ordinal) => throw new NotSupportedException();

    public override byte GetByte(int ordinal) => throw new NotSupportedException();

    public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) =>
        throw new NotSupportedException();

    public override char GetChar(int ordinal) => throw new NotSupportedException();

    public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) =>
        throw new NotSupportedException();

    public override string GetDataTypeName(int ordinal) => throw new NotSupportedException();

    public override DateTime GetDateTime(int ordinal) => throw new NotSupportedException();

    public override decimal GetDecimal(int ordinal) => throw new NotSupportedException();

    public override double GetDouble(int ordinal) => throw new NotSupportedException();

    public override IEnumerator GetEnumerator() => throw new NotSupportedException();

    public override Type GetFieldType(int ordinal) => throw new NotSupportedException();

    public override float GetFloat(int ordinal) => throw new NotSupportedException();

    public override Guid GetGuid(int ordinal) => throw new NotSupportedException();

    public override short GetInt16(int ordinal) => throw new NotSupportedException();

    public override int GetInt32(int ordinal) => throw new NotSupportedException();

    public override long GetInt64(int ordinal) => throw new NotSupportedException();

    public override string GetName(int ordinal) => throw new NotSupportedException();

    public override int GetOrdinal(string name) => throw new NotSupportedException();

    public override object GetValue(int ordinal) => throw new NotSupportedException();

    public override int GetValues(object[] values) => throw new NotSupportedException();
}
