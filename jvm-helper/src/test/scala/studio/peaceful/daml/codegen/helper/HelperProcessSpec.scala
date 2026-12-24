// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

package studio.peaceful.daml.codegen.helper

import org.scalatest.matchers.should.Matchers
import org.scalatest.wordspec.AnyWordSpec

import java.nio.charset.StandardCharsets
import java.nio.file.{Files, Path}
import scala.jdk.CollectionConverters._

object HelperProcessSpec {
  final case class Outcome(exitCode: Int, stdoutBytes: Long, stderr: String)
}

class HelperProcessSpec extends AnyWordSpec with Matchers {
  import HelperProcessSpec.Outcome

  private def runHelperProcess(arguments: String*): Outcome = {
    val classpath = new String(
      getClass.getResourceAsStream("/helper-runtime-classpath.txt").readAllBytes(),
      StandardCharsets.UTF_8
    )
    val javaBinary = Path.of(System.getProperty("java.home"), "bin", "java").toString
    val stderrFile = Files.createTempFile("helper-stderr-", ".txt")
    val stdoutFile = Files.createTempFile("helper-stdout-", ".bin")
    try {
      val command = Seq(javaBinary, "-cp", classpath, "studio.peaceful.daml.codegen.helper.Decode") ++ arguments
      val process = new ProcessBuilder(command.asJava)
        .redirectError(stderrFile.toFile)
        .redirectOutput(stdoutFile.toFile)
        .start()
      val exitCode = process.waitFor()
      Outcome(exitCode, Files.size(stdoutFile), Files.readString(stderrFile))
    } finally {
      Files.deleteIfExists(stderrFile)
      Files.deleteIfExists(stdoutFile)
    }
  }

  "The helper process" should {

    "write nothing to stderr when it decodes a valid DAR" in {
      val directory = Files.createTempDirectory("helper-process-")
      val dar       = SyntheticDar.write(directory, "quiet-wallet", "1.0.0")

      val outcome = runHelperProcess("--dar", dar.toString, "--stdout")

      outcome.exitCode shouldBe 0
      outcome.stderr shouldBe ""
      outcome.stdoutBytes should be > 0L
    }

    "report a malformed DAR on stderr and exit 1" in {
      val directory = Files.createTempDirectory("helper-process-")
      val dar       = directory.resolve("broken.dar")
      Files.write(dar, "this is not a zip archive".getBytes(StandardCharsets.UTF_8))

      val outcome = runHelperProcess("--dar", dar.toString, "--stdout")

      outcome.exitCode shouldBe 1
      outcome.stderr should startWith("Failed to read DAR")
      outcome.stderr should include("broken.dar")
      outcome.stdoutBytes shouldBe 0L
    }
  }
}
