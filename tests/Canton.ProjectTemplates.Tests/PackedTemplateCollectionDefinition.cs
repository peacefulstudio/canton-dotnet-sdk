// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Xunit;

namespace Canton.ProjectTemplates.Tests;

[CollectionDefinition(PackedTemplateCollectionDefinition.Name)]
public sealed class PackedTemplateCollectionDefinition : ICollectionFixture<PackedTemplateFixture>
{
    public const string Name = "PackedTemplate";
}
