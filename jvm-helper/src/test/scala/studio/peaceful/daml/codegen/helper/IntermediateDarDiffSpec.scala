// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

package studio.peaceful.daml.codegen.helper

import studio.peaceful.daml.codegen.intermediate.intermediate_dar.{
  DataType,
  Field,
  IntermediateDar,
  IntermediateModule,
  IntermediatePackage,
  Record,
}

import org.scalatest.matchers.should.Matchers
import org.scalatest.wordspec.AnyWordSpec

class IntermediateDarDiffSpec extends AnyWordSpec with Matchers {

  private def recordWithFields(fieldNames: String*): DataType =
    DataType(
      name = "Wallet",
      shape = DataType.Shape.Record(Record(fields = fieldNames.map(name => Field(name = name)))),
    )

  private def darWithDataType(dataType: DataType, packageVersion: String = "1.0.0"): IntermediateDar =
    IntermediateDar(
      main = Some(
        IntermediatePackage(
          packageName = "wallet",
          packageVersion = packageVersion,
          modules = Seq(IntermediateModule(nameSegments = Seq("Main"), dataTypes = Seq(dataType))),
        )
      )
    )

  "IntermediateDarDiff.differences" should {

    "report nothing for equal DARs" in {
      val dar = darWithDataType(recordWithFields("owner", "amount"))

      IntermediateDarDiff.differences(dar, dar) shouldBe Seq.empty
    }

    "name the field of the definition that differs" in {
      val left  = darWithDataType(recordWithFields("owner", "amount"))
      val right = darWithDataType(recordWithFields("owner", "total"))

      IntermediateDarDiff.differences(left, right) shouldBe Seq(
        "main.modules[0].data_types[0].record.fields[1].name: \"amount\" != \"total\""
      )
    }

    "report every differing field, in field-number order" in {
      val left  = darWithDataType(recordWithFields("owner"), packageVersion = "1.0.0")
      val right = darWithDataType(recordWithFields("holder"), packageVersion = "1.0.1")

      IntermediateDarDiff.differences(left, right) shouldBe Seq(
        "main.package_version: \"1.0.0\" != \"1.0.1\"",
        "main.modules[0].data_types[0].record.fields[0].name: \"owner\" != \"holder\"",
      )
    }

    "report a repeated field whose lengths differ" in {
      val left  = darWithDataType(recordWithFields("owner", "amount"))
      val right = darWithDataType(recordWithFields("owner"))

      IntermediateDarDiff.differences(left, right) shouldBe Seq(
        "main.modules[0].data_types[0].record.fields: 2 elements != 1 element"
      )
    }

    "report a message present on one side only" in {
      val left  = darWithDataType(recordWithFields("owner"))
      val right = IntermediateDar()

      IntermediateDarDiff.differences(left, right) shouldBe Seq("main: present != absent")
    }
  }
}
