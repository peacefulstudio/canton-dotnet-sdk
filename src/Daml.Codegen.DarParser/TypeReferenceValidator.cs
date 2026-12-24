// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Com.DigitalAsset.Daml.Lf.Archive.DamlLf2;

namespace Daml.Codegen.DarParser;

/// <summary>
/// Checks every type position of a package, including those the conversion never reaches: the
/// fields of data types it strips as non-serializable. The JVM helper decodes all of them through
/// Daml's own archive decoder, so a malformed reference there must fail here too.
/// </summary>
internal static class TypeReferenceValidator
{
    internal static void Validate(Package package, PackageContext ctx)
    {
        foreach (var module in package.Modules)
        {
            foreach (var dataType in module.DataTypes)
            {
                ValidateDataType(dataType, ctx);
            }

            foreach (var template in module.Templates)
            {
                ValidateTemplate(template, ctx);
            }

            foreach (var iface in module.Interfaces)
            {
                ValidateInterface(iface, ctx);
            }
        }
    }

    private static void ValidateDataType(DefDataType dataType, PackageContext ctx)
    {
        switch (dataType.DataConsCase)
        {
            case DefDataType.DataConsOneofCase.Record:
                foreach (var field in dataType.Record.Fields_)
                {
                    ctx.ValidateTypeReferences(field.Type);
                }
                break;
            case DefDataType.DataConsOneofCase.Variant:
                foreach (var field in dataType.Variant.Fields_)
                {
                    ctx.ValidateTypeReferences(field.Type);
                }
                break;
        }
    }

    private static void ValidateTemplate(DefTemplate template, PackageContext ctx)
    {
        if (template.Key != null)
        {
            ctx.ValidateTypeReferences(template.Key.Type);
        }

        ValidateChoices(template.Choices, ctx);

        foreach (var impl in template.Implements)
        {
            ctx.GetReferencedPackageId(impl.Interface);
        }
    }

    private static void ValidateInterface(DefInterface iface, PackageContext ctx)
    {
        ctx.ValidateTypeReferences(iface.View);

        foreach (var method in iface.Methods)
        {
            ctx.ValidateTypeReferences(method.Type);
        }

        ValidateChoices(iface.Choices, ctx);
    }

    private static void ValidateChoices(IEnumerable<TemplateChoice> choices, PackageContext ctx)
    {
        foreach (var choice in choices)
        {
            if (choice.ArgBinder != null)
            {
                ctx.ValidateTypeReferences(choice.ArgBinder.Type);
            }
            ctx.ValidateTypeReferences(choice.RetType);
        }
    }
}
