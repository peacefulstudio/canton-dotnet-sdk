// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Daml.Codegen.CSharp;
using Daml.Codegen.Intermediate.Model;

namespace Daml.Codegen.Tooling;

internal static class StdlibNameValidation
{
    public static void Require(DamlDataType dataType)
    {
        RequireDotted(dataType.Name, "data type name");
        foreach (var typeParameter in dataType.TypeParams)
        {
            RequireIdentifier(typeParameter, "type parameter");
        }

        switch (dataType.Definition)
        {
            case DamlRecordDefinition record:
                foreach (var field in record.Fields)
                {
                    RequireIdentifier(field.Name, "field name");
                    field.Type.Accept(TypeNameValidator.Instance);
                }
                break;
            case DamlVariantDefinition variant:
                foreach (var constructor in variant.Constructors)
                {
                    RequireIdentifier(constructor.Name, "variant constructor");
                    constructor.ArgumentType?.Accept(TypeNameValidator.Instance);
                }
                break;
            case DamlEnumDefinition enumeration:
                foreach (var constructor in enumeration.Constructors)
                {
                    RequireIdentifier(constructor, "enum constructor");
                }
                break;
        }
    }

    private static void RequireIdentifier(string value, string kind)
    {
        if (!IntermediateDarReader.IsIdentifier(value))
        {
            throw Rejected(value, kind, "[A-Za-z_$][A-Za-z0-9_$]*");
        }
    }

    private static void RequireDotted(string value, string kind)
    {
        if (!IntermediateDarReader.IsDottedIdentifier(value))
        {
            throw Rejected(value, kind, "period-separated [A-Za-z_$][A-Za-z0-9_$]* segments");
        }
    }

    private static void RequirePackageId(string value)
    {
        if (value.Length > 0 && !IntermediateDarReader.IsPackageId(value))
        {
            throw Rejected(value, "type reference package id", "empty, or 64 lowercase hexadecimal characters");
        }
    }

    private static InvalidDataException Rejected(string value, string kind, string grammar) =>
        new(
            $"Stdlib {kind} '{value}' is outside the Daml-LF grammar ({grammar}). Names outside it are rejected " +
            "because the emitter interpolates them into generated C# source and string literals.");

    private sealed class TypeNameValidator : IDamlTypeVisitor<bool>
    {
        public static TypeNameValidator Instance { get; } = new();

        public bool VisitPrimitive(DamlPrimitiveType type) => true;

        public bool VisitTypeRef(DamlTypeRef type)
        {
            RequirePackageId(type.PackageId);
            RequireDotted(type.Module, "type reference module");
            RequireDotted(type.Name, "type reference name");
            return true;
        }

        public bool VisitTypeApp(DamlTypeApp type)
        {
            type.Base.Accept(this);
            foreach (var argument in type.Arguments)
            {
                argument.Accept(this);
            }
            return true;
        }

        public bool VisitTypeVar(DamlTypeVar type)
        {
            RequireIdentifier(type.Name, "type variable");
            return true;
        }

        public bool VisitList(DamlListType type) => type.Element.Accept(this);

        public bool VisitOptional(DamlOptionalType type) => type.Value.Accept(this);

        public bool VisitTextMap(DamlTextMapType type) => type.Value.Accept(this);

        public bool VisitGenMap(DamlGenMapType type)
        {
            type.Key.Accept(this);
            return type.Value.Accept(this);
        }

        public bool VisitContractId(DamlContractIdType type) => type.Payload.Accept(this);
    }
}
