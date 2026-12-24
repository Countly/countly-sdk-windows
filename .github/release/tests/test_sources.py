import tempfile
import unittest
from pathlib import Path

from plan import plan_for_tag
from sources import changelog_section, check_version_sources, clip_notes, release_notes
from tests.support import repository_config, write_core, write_file, write_ui


class SourcesTest(unittest.TestCase):
    """Version sources and changelog notes."""

    def setUp(self):
        """The configuration and an empty fake checkout."""
        self.config = repository_config()
        self.root = Path(tempfile.mkdtemp())

    def problems(self, tag):
        """Version source problems of the fake checkout for a tag."""
        return check_version_sources(self.root, plan_for_tag(self.config, tag), self.config)

    def test_every_source_matching_the_tag_passes(self):
        """Every source matching the tag passes."""
        write_core(self.root, "26.9.0", "## 26.9.0\n* Change.\n")
        write_ui(self.root, "26.9.0", "## 26.9.0\n* UI change.\n")
        self.assertEqual(self.problems("26.9.0"), [])
        self.assertEqual(self.problems("26.9.0-ui"), [])

    def test_each_straggler_is_named_with_the_version_it_holds(self):
        """Each straggler is named with the version it holds."""
        write_core(self.root, "26.9.0", "## 26.9.0\n", nuspec="26.8.0", sdk="26.8.1", file="26.8.0.0", test="26.8.0")
        self.assertEqual(self.problems("26.9.0"), [
            "nuget/Countly.nuspec: version is 26.8.0, the tag says 26.9.0",
            "countlyCommon/countlyCommon/CountlyBase.cs: version is 26.8.1, the tag says 26.9.0",
            "netstd/Countly/Countly.csproj: version is 26.8.0.0, the tag says 26.9.0.0",
            "net35/Countly/Properties/AssemblyInfo.cs: version is 26.8.0.0, the tag says 26.9.0.0",
            "net45/Countly/Properties/AssemblyInfo.cs: version is 26.8.0.0, the tag says 26.9.0.0",
            "countlyCommon/TestingRelated/TestHelper.cs: version is 26.8.0, the tag says 26.9.0",
            "countlyCommon/TestingRelated/RequestTestCases.cs: version is 26.8.0, the tag says 26.9.0",
        ])

    def test_the_commented_out_assembly_version_line_is_not_read(self):
        """The commented out assembly version line is not read."""
        write_core(self.root, "26.9.0", "## 26.9.0\n")
        write_file(self.root, "net35/Countly/Properties/AssemblyInfo.cs", '// [assembly: AssemblyFileVersion("1.0.0.0")]\n[assembly: AssemblyFileVersion("26.9.0.0")]\n')
        self.assertEqual(self.problems("26.9.0"), [])

    def test_a_release_candidate_needs_the_suffix_in_versions_but_not_in_file_versions_nor_a_changelog_heading(self):
        """A release candidate needs the suffix in versions but not in file versions nor a changelog heading."""
        write_core(self.root, "26.9.0-rc1", "## XX.XX.XX\n* Coming.\n")
        self.assertEqual(self.problems("26.9.0-rc1"), [])

    def test_a_final_release_needs_its_changelog_heading_and_no_placeholder(self):
        """A final release needs its changelog heading and no placeholder."""
        write_core(self.root, "26.9.0", "## XX.XX.XX\n* Waiting.\n\n## 26.8.0\n* Old.\n")
        self.assertEqual(self.problems("26.9.0"), [
            "CHANGELOG.md: no '## 26.9.0' heading",
            "CHANGELOG.md: still has a '## XX.XX.XX' heading; move its lines under '## 26.9.0'",
        ])

    def test_missing_files_are_reported(self):
        """Missing files are reported."""
        self.assertIn("ui/Countly.UI.WebView2/Countly.UI.WebView2.csproj does not exist", self.problems("26.9.0-ui"))

    def test_notes_are_the_changelog_section_and_a_candidate_takes_the_placeholder_section(self):
        """Notes are the changelog section and a candidate takes the placeholder section."""
        write_core(self.root, "26.9.0", "## 26.9.0\n\n* Change.\n  more\n\n## 26.8.0\n* Old.\n")
        self.assertEqual(release_notes(self.root, plan_for_tag(self.config, "26.9.0"), self.config), ("* Change.\n  more\n", []))
        write_core(self.root, "26.9.0-rc1", "## XX.XX.XX\n* Soon.\n\n## 26.8.0\n* Old.\n")
        self.assertEqual(release_notes(self.root, plan_for_tag(self.config, "26.9.0-rc1"), self.config), ("* Soon.\n", []))

    def test_a_heading_inside_a_code_block_does_not_end_the_section(self):
        """A heading inside a code block does not end the section."""
        text = "## 26.9.0\n* Example:\n```\n## not a heading\n```\n* Last.\n## 26.8.0\n"
        self.assertEqual(changelog_section(text, "26.9.0"), "* Example:\n```\n## not a heading\n```\n* Last.\n")
        self.assertIsNone(changelog_section(text, "26.7.0"))

    def test_a_section_with_a_snippet_on_one_line_or_a_block_on_a_bullet_ends_at_the_next_heading(self):
        """Only a line that leaves its code block open or closes one counts, wherever the backticks stand in it."""
        self.assertEqual(changelog_section("## 26.9.0\n* Run:\n```make```\n## 26.8.0\n* Old.\n", "26.9.0"), "* Run:\n```make```\n")
        self.assertEqual(changelog_section("## 26.9.0\n* ```markdown\n## No release\n  ```\n## 26.8.0\n* Old.\n", "26.9.0"), "* ```markdown\n## No release\n  ```\n")

    def test_notes_that_fit_are_not_clipped(self):
        """Notes exactly as long as the limit come back unchanged, without the tail."""
        notes = "* Added a.\n\n* Fixed b."
        self.assertEqual(clip_notes(notes, len(notes), "...\nmore"), notes)

    def test_clipped_notes_keep_whole_lines_and_end_with_the_tail(self):
        """The cut falls after the last whole line that fits with the tail: two lines fill a limit of 30 exactly, so one
        character less leaves one line."""
        notes = "* Added a.\n* Added b.\n\n* Fixed c.\n* Fixed d."
        clipped = clip_notes(notes, 30, "...\nmore")
        self.assertEqual(clipped, "* Added a.\n* Added b.\n...\nmore")
        self.assertEqual(len(clipped), 30)
        self.assertEqual(clip_notes(notes, 29, "...\nmore"), "* Added a.\n...\nmore")

    def test_clipping_drops_the_blank_line_before_the_tail(self):
        """A blank line kept just before the cut does not end up between the notes and the tail."""
        notes = "* Added a.\n\n* Fixed c.\n* Fixed d."
        self.assertEqual(clip_notes(notes, 25, "...\nmore"), "* Added a.\n...\nmore")

    def test_a_line_longer_than_the_limit_is_cut_after_a_word(self):
        """A line that cannot fit is cut inside, also after a short first line, so the notes never shrink to the tail."""
        self.assertEqual(clip_notes("* Added a long line without an end.", 30, "...\nmore"), "* Added a long line\n...\nmore")
        self.assertEqual(clip_notes("New:\nAdded a long line without an end.", 30, "...\nmore"), "New:\nAdded a long\n...\nmore")

    def test_a_code_block_that_crosses_the_cut_is_left_out(self):
        """The block goes together with the line it starts on, and one that ends before the cut stays."""
        block = "  ```xml\n  <a/>\n  <b/>\n  ```"
        self.assertEqual(clip_notes(f"* Added a long line:\n{block}\n* Fixed b.", 45, "...\nmore"), "* Added a long line:\n...\nmore")
        self.assertEqual(clip_notes(f"* Added a long line.\n* ```xml\n  <a/>\n  <b/>\n  ```\n* Fixed b.", 45, "...\nmore"), "* Added a long line.\n...\nmore")
        self.assertEqual(clip_notes(f"* Added a:\n{block}\n* Fixed b.\n* Fixed c.", 50, "...\nmore"), f"* Added a:\n{block}\n...\nmore")

    def test_a_code_block_never_costs_more_than_half_of_the_notes(self):
        """A block that starts early is cut inside, and a snippet that ends on its own line is no open block."""
        lines = "  line\n" * 20
        self.assertEqual(clip_notes(f"* A:\n  ```\n{lines}  ```", 60, "...\nmore"), "* A:\n  ```\n" + "  line\n" * 5 + "...\nmore")
        self.assertEqual(clip_notes(f"* A:\n  ```make```\n{lines}", 60, "...\nmore"), "* A:\n  ```make```\n" + "  line\n" * 4 + "...\nmore")

    def test_a_long_word_is_cut_at_the_limit(self):
        """A line without a blank to cut at fills the limit exactly."""
        clipped = clip_notes("* " + "a" * 40 + "\n* Fixed b.", 30, "...\nmore")
        self.assertEqual(clipped, "* " + "a" * 19 + "\n...\nmore")
        self.assertEqual(len(clipped), 30)
