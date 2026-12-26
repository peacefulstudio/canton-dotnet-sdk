// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

package studio.peaceful.daml.codegen.helper

import studio.peaceful.daml.codegen.intermediate.intermediate_dar.IntermediateDar

import org.scalatest.{BeforeAndAfterAll, EitherValues}
import org.scalatest.matchers.should.Matchers
import org.scalatest.wordspec.AnyWordSpec

import java.nio.file.{Files, Path}

class PatchPairDeterminismSpec extends AnyWordSpec with Matchers with EitherValues with BeforeAndAfterAll {

  private val workDirectory: Path = Files.createTempDirectory("patch-pair-")

  override protected def afterAll(): Unit = {
    workDirectory.toFile.listFiles().foreach(_.delete())
    Files.deleteIfExists(workDirectory)
  }

  private def schemaDecodeBytes(dar: Path): Array[Byte] = {
    val out = workDirectory.resolve(s"${dar.getFileName}.binpb")
    Decode.run(Decode.ParsedArgs(dar, Decode.ProtoOutput.File(out), schemaOnly = true)).value
    Files.readAllBytes(out)
  }

  private def withoutPackageIdentity(dar: IntermediateDar): IntermediateDar =
    IntermediateDar.fromAscii(
      dar.toProtoString.replace(dar.getMain.packageId, "main-package-id")
    ).update(_.main.packageVersion := "")

  private val patchZero = SyntheticDar.write(workDirectory, "wallet", "1.0.0")
  private val patchOne  = SyntheticDar.write(workDirectory, "wallet", "1.0.1")

  "Schema-mode decode of two DARs that differ only by package patch version" should {

    "differ in nothing but the package id wherever it is written and the package version" in {
      val differences = IntermediateDarDiff.differences(
        IntermediateDar.parseFrom(schemaDecodeBytes(patchZero)),
        IntermediateDar.parseFrom(schemaDecodeBytes(patchOne)),
      )

      differences.map(_.takeWhile(_ != ':')) shouldBe Seq(
        "main.package_id",
        "main.package_version",
        "main.modules[0].data_types[2].record.fields[2].type.type_con.package_id",
        "main.modules[0].templates[0].choices[0].argument_type.type_con.package_id",
        "main.modules[0].templates[0].choices[0].return_type.type_con.package_id",
      )
    }

    "produce byte-identical Intermediate DARs once the package identity is set aside" in {
      val first  = withoutPackageIdentity(IntermediateDar.parseFrom(schemaDecodeBytes(patchZero)))
      val second = withoutPackageIdentity(IntermediateDar.parseFrom(schemaDecodeBytes(patchOne)))

      IntermediateDarDiff.differences(first, second) shouldBe Seq.empty
      first.toByteArray shouldBe second.toByteArray
    }

    "carry the declared types through the decode" in {
      val decoded = IntermediateDar.parseFrom(schemaDecodeBytes(patchZero))

      val dataTypes = decoded.getMain.modules.flatMap(_.dataTypes).map(dataType => dataType.name -> dataType.shape.isRecord)
      dataTypes shouldBe Seq("Currency" -> false, "TransferArgs" -> true, "Wallet" -> true)
      decoded.getMain.modules.flatMap(_.templates).map(_.name) shouldBe Seq("Wallet")
      decoded.getMain.modules.flatMap(_.templates).flatMap(_.choices).map(_.name) shouldBe Seq("Transfer")
      decoded.getMain.packageVersion shouldBe "1.0.0"
    }
  }

  "The patch-pair comparison" should {

    "name the field of the definition that diverges" in {
      val renamed = SyntheticDar.write(workDirectory, "wallet", "1.0.2", amountFieldName = "total")

      val differences = IntermediateDarDiff.differences(
        withoutPackageIdentity(IntermediateDar.parseFrom(schemaDecodeBytes(patchZero))),
        withoutPackageIdentity(IntermediateDar.parseFrom(schemaDecodeBytes(renamed))),
      )

      differences shouldBe Seq("main.modules[0].data_types[2].record.fields[1].name: \"amount\" != \"total\"")
    }
  }
}
