// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

package studio.peaceful.daml.codegen.helper

import studio.peaceful.daml.codegen.intermediate.intermediate_dar.IntermediateDar

import scalapb.descriptors.{PEmpty, PMessage, PRepeated, PString, PValue}

/** Structural comparison of two `IntermediateDar` messages that names every
  * divergence by its path through the proto (`main.modules[0].data_types[1]...`),
  * so a failing equality check says which field of which definition differs.
  */
object IntermediateDarDiff {

  def differences(left: IntermediateDar, right: IntermediateDar): Seq[String] =
    compare("", left.toPMessage, right.toPMessage)

  private def compare(path: String, left: PValue, right: PValue): Seq[String] =
    (left, right) match {
      case (PMessage(leftFields), PMessage(rightFields)) =>
        (leftFields.keySet ++ rightFields.keySet).toSeq.sortBy(_.number).flatMap { field =>
          compare(
            join(path, field.name),
            leftFields.getOrElse(field, PEmpty),
            rightFields.getOrElse(field, PEmpty),
          )
        }
      case (PRepeated(leftItems), PRepeated(rightItems)) =>
        val lengthDifference =
          if (leftItems.size == rightItems.size) Seq.empty
          else Seq(s"$path: ${elements(leftItems.size)} != ${elements(rightItems.size)}")
        lengthDifference ++ leftItems.zip(rightItems).zipWithIndex.flatMap { case ((l, r), index) =>
          compare(s"$path[$index]", l, r)
        }
      case (PEmpty, PEmpty) => Seq.empty
      case (l, r) if l == r => Seq.empty
      case (l, r)           => Seq(s"$path: ${render(l)} != ${render(r)}")
    }

  private def join(path: String, name: String): String = if (path.isEmpty) name else s"$path.$name"

  private def elements(count: Int): String = if (count == 1) "1 element" else s"$count elements"

  private def render(value: PValue): String = value match {
    case PEmpty      => "absent"
    case PMessage(_) => "present"
    case PString(s)  => "\"" + s + "\""
    case other       => other.toString
  }
}
