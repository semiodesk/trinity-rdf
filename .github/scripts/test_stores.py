"""Tests for stores.py, run by `python3 -m unittest discover -s .github/scripts`.

`images()` reads each suite's pinned images out of its C# fixture with a regex. When Testcontainers 4
moved the image into the builder's constructor, that regex would have stopped matching without a word:
check.sh would have skipped its "image not pulled" pre-check and let the suite pull gigabytes with its
output hidden. These tests make a spelling the regex misses fail here instead.
"""
import os
import re
import unittest
from unittest import mock

import stores
from changed_lines import repo_root
from stores import IMAGE, STORES, adapter_of, affected, images


class FindsEveryPinnedImage(unittest.TestCase):
    def test_every_suite_pins_an_image(self):
        for store in STORES:
            with self.subTest(store=store):
                self.assertTrue(images(store), f"no container image found in tests/Trinity.Tests.{store}/*.cs")

    def test_every_image_is_pinned_to_a_tag(self):
        # The fixtures pin exact versions so an upstream push to :latest cannot redden a branch that
        # changed nothing; an untagged image means :latest.
        for store in STORES:
            for image in images(store):
                with self.subTest(store=store, image=image):
                    name, _, tag = image.rpartition(":")
                    self.assertTrue(name and "/" not in tag, f"{image} has no tag")
                    self.assertNotEqual(tag, "latest")

    def test_both_builder_spellings(self):
        source = '''
            new ContainerBuilder("a/b:1.0")
            new ContainerBuilder().WithImage("c/d:2.0")
            new ContainerBuilder(image)
        '''
        self.assertEqual(IMAGE.findall(source), ["a/b:1.0", "c/d:2.0"])


class TwoSuitesForOneAdapter(unittest.TestCase):
    def affected_by(self, *paths):
        with mock.patch.object(stores, "changed_paths", return_value=set(paths)):
            return affected("HEAD")

    def test_the_adapter_runs_both_fuseki_suites(self):
        self.assertEqual(self.affected_by("Trinity.Fuseki/FusekiStore.cs"), ["Fuseki", "Fuseki5"])

    def test_the_shared_sources_run_both_fuseki_suites(self):
        self.assertEqual(self.affected_by("tests/Trinity.Tests.Fuseki/FusekiStoreTest.cs"), ["Fuseki", "Fuseki5"])

    def test_the_fuseki_5_project_runs_only_itself(self):
        self.assertEqual(self.affected_by("tests/Trinity.Tests.Fuseki5/FusekiContainer.Image.cs"), ["Fuseki5"])

    def test_the_adapter_is_named_once(self):
        self.assertEqual(adapter_of("Trinity.Fuseki/FusekiStore.cs"), "Fuseki")

    def test_the_two_suites_pin_different_images(self):
        self.assertFalse(set(images("Fuseki")) & set(images("Fuseki5")))


class CiRunsTheSameSuites(unittest.TestCase):
    def test_the_matrix_names_every_store(self):
        with open(os.path.join(repo_root(), ".github", "workflows", "ci.yml"), encoding="utf-8") as handle:
            matrix = re.search(r"^\s+store: \[([^\]]+)\]", handle.read(), re.MULTILINE)
        self.assertEqual([s.strip() for s in matrix.group(1).split(",")], list(STORES))


if __name__ == "__main__":
    unittest.main()
