// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

package studio.peaceful.daml.codegen.helper

import com.digitalasset.daml.lf.archive.{DamlLf, DamlLf2}
import com.google.protobuf.ByteString

import java.nio.file.{Files, Path}
import java.security.MessageDigest
import java.util.zip.{ZipEntry, ZipOutputStream}

/** Writes a single-package Daml-LF 2 DAR assembled in memory, so a spec can
  * vary one piece of package metadata and nothing else.
  *
  * The package declares one module `Main` holding a record `Wallet`
  * (`owner: Party`, `amount: Int64`, `currency: Currency`), an enum
  * `Currency` (`Euro | Dollar`), a record `TransferArgs` (`recipient: Party`)
  * and a template over `Wallet` whose choice `Transfer` takes `TransferArgs`
  * and returns `Wallet`. Types that point back into the package are written
  * with the self package reference, as real DARs do.
  */
object SyntheticDar {

  private val LanguageMinor = "1"

  private val Main         = "Main"
  private val Wallet       = "Wallet"
  private val Currency     = "Currency"
  private val TransferArgs = "TransferArgs"
  private val Owner        = "owner"
  private val CurrencyField = "currency"
  private val Recipient    = "recipient"
  private val Euro         = "Euro"
  private val Dollar       = "Dollar"
  private val Transfer     = "Transfer"
  private val This         = "this"
  private val Self         = "self"
  private val Arg          = "arg"

  private val AmountFieldIndex = 5

  private val PartyType        = 0
  private val Int64Type        = 1
  private val CurrencyType     = 2
  private val TransferArgsType = 3
  private val WalletType       = 4

  def write(directory: Path, packageName: String, packageVersion: String, amountFieldName: String = "amount"): Path = {
    val dalf = archive(packageName, packageVersion, amountFieldName)
    val dar  = directory.resolve(s"$packageName-$packageVersion.dar")
    val out  = new ZipOutputStream(Files.newOutputStream(dar))
    try {
      entry(out, "META-INF/MANIFEST.MF", manifest(packageName, packageVersion).getBytes("UTF-8"))
      entry(out, dalfName(packageName, packageVersion), dalf.toByteArray)
    } finally out.close()
    dar
  }

  private def dalfName(packageName: String, packageVersion: String): String =
    s"$packageName-$packageVersion.dalf"

  private def manifest(packageName: String, packageVersion: String): String =
    s"""Manifest-Version: 1.0
       |Created-By: synthetic
       |Main-Dalf: ${dalfName(packageName, packageVersion)}
       |Dalfs: ${dalfName(packageName, packageVersion)}
       |Format: daml-lf
       |Encryption: non-encrypted
       |""".stripMargin

  private def entry(out: ZipOutputStream, name: String, content: Array[Byte]): Unit = {
    out.putNextEntry(new ZipEntry(name))
    out.write(content)
    out.closeEntry()
  }

  private def archive(packageName: String, packageVersion: String, amountFieldName: String): DamlLf.Archive = {
    val payload = DamlLf.ArchivePayload
      .newBuilder()
      .setMinor(LanguageMinor)
      .setDamlLf2(`package`(packageName, packageVersion, amountFieldName).toByteString)
      .build()
      .toByteString
    DamlLf.Archive
      .newBuilder()
      .setHashFunction(DamlLf.HashFunction.SHA256)
      .setPayload(payload)
      .setHash(sha256Hex(payload))
      .build()
  }

  private def sha256Hex(bytes: ByteString): String =
    MessageDigest.getInstance("SHA-256").digest(bytes.toByteArray).map(byte => f"$byte%02x").mkString

  private def `package`(packageName: String, packageVersion: String, amountFieldName: String): DamlLf2.Package = {
    val names = Vector(
      Main, Wallet, Currency, TransferArgs, Owner, amountFieldName, CurrencyField, Recipient, Euro, Dollar,
      Transfer, This, Self, Arg,
    )
    val strings = names ++ Vector(packageName, packageVersion)
    val builder = DamlLf2.Package.newBuilder()
    strings.foreach(builder.addInternedStrings)
    names.indices.foreach(index =>
      builder.addInternedDottedNames(DamlLf2.InternedDottedName.newBuilder().addSegmentsInternedStr(index))
    )
    internedTypes(strings).foreach(builder.addInternedTypes)
    builder
      .setMetadata(
        DamlLf2.PackageMetadata
          .newBuilder()
          .setNameInternedStr(strings.indexOf(packageName))
          .setVersionInternedStr(strings.indexOf(packageVersion))
      )
      .addModules(module(strings))
      .build()
  }

  private def internedTypes(strings: Vector[String]): Vector[DamlLf2.Type.Builder] =
    Vector(
      builtinType(DamlLf2.BuiltinType.PARTY),
      builtinType(DamlLf2.BuiltinType.INT64),
      selfType(strings.indexOf(Currency)),
      selfType(strings.indexOf(TransferArgs)),
      selfType(strings.indexOf(Wallet)),
    )

  private def builtinType(builtin: DamlLf2.BuiltinType): DamlLf2.Type.Builder =
    DamlLf2.Type.newBuilder().setBuiltin(DamlLf2.Type.Builtin.newBuilder().setBuiltin(builtin))

  private def selfType(nameIndex: Int): DamlLf2.Type.Builder =
    DamlLf2.Type
      .newBuilder()
      .setCon(
        DamlLf2.Type.Con
          .newBuilder()
          .setTycon(
            DamlLf2.TypeConId
              .newBuilder()
              .setModule(
                DamlLf2.ModuleId
                  .newBuilder()
                  .setPackageId(
                    DamlLf2.SelfOrImportedPackageId.newBuilder().setSelfPackageId(DamlLf2.Unit.getDefaultInstance)
                  )
                  .setModuleNameInternedDname(0)
              )
              .setNameInternedDname(nameIndex)
          )
      )

  private def module(strings: Vector[String]): DamlLf2.Module.Builder =
    DamlLf2.Module
      .newBuilder()
      .setNameInternedDname(strings.indexOf(Main))
      .setFlags(
        DamlLf2.FeatureFlags
          .newBuilder()
          .setForbidPartyLiterals(true)
          .setDontDivulgeContractIdsInCreateArguments(true)
          .setDontDiscloseNonConsumingChoicesToObservers(true)
      )
      .addDataTypes(
        record(
          strings.indexOf(Wallet),
          field(strings.indexOf(Owner), PartyType),
          field(AmountFieldIndex, Int64Type),
          field(strings.indexOf(CurrencyField), CurrencyType),
        )
      )
      .addDataTypes(currency(strings))
      .addDataTypes(record(strings.indexOf(TransferArgs), field(strings.indexOf(Recipient), PartyType)))
      .addTemplates(template(strings))

  private def record(nameIndex: Int, fields: DamlLf2.FieldWithType.Builder*): DamlLf2.DefDataType.Builder = {
    val recordFields = DamlLf2.DefDataType.Fields.newBuilder()
    fields.foreach(recordFields.addFields)
    DamlLf2.DefDataType
      .newBuilder()
      .setNameInternedDname(nameIndex)
      .setSerializable(true)
      .setRecord(recordFields)
  }

  private def currency(strings: Vector[String]): DamlLf2.DefDataType.Builder =
    DamlLf2.DefDataType
      .newBuilder()
      .setNameInternedDname(strings.indexOf(Currency))
      .setSerializable(true)
      .setEnum(
        DamlLf2.DefDataType.EnumConstructors
          .newBuilder()
          .addConstructorsInternedStr(strings.indexOf(Euro))
          .addConstructorsInternedStr(strings.indexOf(Dollar))
      )

  private def field(nameIndex: Int, typeIndex: Int): DamlLf2.FieldWithType.Builder =
    DamlLf2.FieldWithType.newBuilder().setFieldInternedStr(nameIndex).setType(internedType(typeIndex))

  private def internedType(typeIndex: Int): DamlLf2.Type.Builder =
    DamlLf2.Type.newBuilder().setInternedType(typeIndex)

  private def unitExpression: DamlLf2.Expr.Builder =
    DamlLf2.Expr.newBuilder().setBuiltinCon(DamlLf2.BuiltinCon.CON_UNIT)

  private def template(strings: Vector[String]): DamlLf2.DefTemplate.Builder =
    DamlLf2.DefTemplate
      .newBuilder()
      .setTyconInternedDname(strings.indexOf(Wallet))
      .setParamInternedStr(strings.indexOf(This))
      .setPrecond(unitExpression)
      .setSignatories(unitExpression)
      .setObservers(unitExpression)
      .addChoices(
        DamlLf2.TemplateChoice
          .newBuilder()
          .setNameInternedStr(strings.indexOf(Transfer))
          .setConsuming(true)
          .setControllers(unitExpression)
          .setObservers(unitExpression)
          .setArgBinder(
            DamlLf2.VarWithType
              .newBuilder()
              .setVarInternedStr(strings.indexOf(Arg))
              .setType(internedType(TransferArgsType))
          )
          .setRetType(internedType(WalletType))
          .setUpdate(unitExpression)
          .setSelfBinderInternedStr(strings.indexOf(Self))
      )
}
