import json
import hashlib
import shutil
import tempfile
import unittest
from pathlib import Path

import numpy as np

from tools.case_support.case_package import (
    CASE_PACKAGE_SCHEMA_VERSION,
    generate_synthetic_case_package,
    validate_case_package,
)
from tools.case_support.virtual_endoscope import (
    ScopeMotionCommand,
    VirtualEndoscopeSimulator,
    VirtualScopeConfig,
)


class SyntheticCasePackageTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls._temporary_root = tempfile.TemporaryDirectory(prefix="quest3-case-tests-")
        cls.temp_root = Path(cls._temporary_root.name)
        cls.case_dir = generate_synthetic_case_package(cls.temp_root / "fixture")

    @classmethod
    def tearDownClass(cls):
        cls._temporary_root.cleanup()

    def _copy_package(self, name):
        destination = self.temp_root / name
        shutil.copytree(self.case_dir, destination)
        return destination

    @staticmethod
    def _read_manifest(package_dir):
        path = package_dir / "case_package.json"
        return json.loads(path.read_text(encoding="utf-8"))

    @staticmethod
    def _write_manifest(package_dir, manifest):
        (package_dir / "case_package.json").write_text(
            json.dumps(manifest, indent=2, sort_keys=True) + "\n",
            encoding="utf-8",
        )

    def test_generated_package_has_unity_raw_volumes_and_matching_models(self):
        result = validate_case_package(self.case_dir)
        manifest = self._read_manifest(self.case_dir)

        self.assertEqual(manifest["schema_version"], CASE_PACKAGE_SCHEMA_VERSION)
        self.assertTrue(manifest["provenance"]["demo_only"])
        self.assertEqual(manifest["provenance"]["source_type"], "synthetic")
        self.assertEqual(manifest["validation"]["clinical_validation"], "not_assessed")
        self.assertEqual(manifest["coordinate_system"]["units"], "mm")
        self.assertEqual(manifest["coordinate_system"]["voxel_axis_order"], ["z", "y", "x"])
        self.assertEqual(result["status"], "valid")
        self.assertEqual(result["clinical_validation"], "not_assessed")
        self.assertEqual(result["validation_scope"], "structural_and_geometry_checks_only")
        self.assertEqual(
            result["collision_check"],
            "bounded sampled centerline/interval clearance; not formal continuous collision detection",
        )
        self.assertIn("permitted_space_grid", result["entry_safety_basis"])
        self.assertGreater(result["known_difference_voxel_count"], 0)
        self.assertTrue(result["entry_safe"])
        self.assertTrue(result["validation_motion_accepted"])
        self.assertGreater(
            manifest["meshes"]["baseline_anatomy"]["triangle_count"], 0
        )
        self.assertGreater(
            manifest["meshes"]["modified_anatomy"]["triangle_count"], 0
        )
        self.assertNotEqual(
            manifest["meshes"]["baseline_anatomy"]["sha256"],
            manifest["meshes"]["modified_anatomy"]["sha256"],
        )
        for volume in manifest["volumes"].values():
            self.assertIn("raw", volume["format"])
            self.assertEqual(volume["linearization"], "C-order; x is fastest-changing")

    def test_generated_package_accepts_20mm_and_small_steering_commands(self):
        manifest = self._read_manifest(self.case_dir)
        shape = tuple(manifest["grid"]["shape_zyx"])

        def read_volume(name):
            spec = manifest["volumes"][name]
            raw = (self.case_dir / spec["path"]).read_bytes()
            return np.frombuffer(raw, dtype=np.dtype(spec["dtype"])).reshape(shape)

        affine = np.asarray(
            manifest["coordinate_system"]["voxel_to_model_mm"], dtype=np.float64
        )
        entry = np.asarray(
            manifest["scope"]["T_model_from_scope_at_entry"], dtype=np.float64
        )
        simulator = VirtualEndoscopeSimulator(
            read_volume("baseline_hu"),
            read_volume("permitted_space"),
            read_volume("baseline_tissue"),
            affine,
            ct_frame_id=manifest["coordinate_system"]["model_frame_id"],
            units="mm",
            entry_pose_ct_from_scope=entry,
            config=VirtualScopeConfig(**manifest["scope"]["simulator_config"]),
        )

        insertion = simulator.command_motion(ScopeMotionCommand(insertion_mm=20.0))
        steering = simulator.command_motion(
            ScopeMotionCommand(yaw_deg=1.0, pitch_deg=0.5)
        )

        self.assertTrue(insertion.accepted, insertion.reason)
        self.assertEqual(insertion.insertion_depth_mm, 20.0)
        self.assertTrue(steering.accepted, steering.reason)

    def test_generator_refuses_unignored_assets_inside_checkout(self):
        checkout_root = Path(__file__).resolve().parents[2]
        forbidden_output = checkout_root / "generated_case_must_not_exist"
        with self.assertRaisesRegex(ValueError, "outside the checkout or inside demo_output"):
            generate_synthetic_case_package(forbidden_output)
        self.assertFalse(forbidden_output.exists())

    def test_generator_allows_ignored_demo_output_directory(self):
        checkout_root = Path(__file__).resolve().parents[2]
        ignored_root = checkout_root / "demo_output"
        ignored_root.mkdir(exist_ok=True)
        with tempfile.TemporaryDirectory(prefix="case-package-test-", dir=ignored_root) as owned:
            owned_root = Path(owned).resolve()
            self.assertEqual(owned_root.parent, ignored_root.resolve())
            package_dir = owned_root / "package"
            result = generate_synthetic_case_package(package_dir)
            self.assertEqual(result, package_dir.resolve())
            self.assertEqual(validate_case_package(package_dir)["status"], "valid")

    def test_validator_rejects_mismatched_volume_grid_metadata(self):
        package_dir = self._copy_package("mismatched-grid")
        manifest = self._read_manifest(package_dir)
        manifest["volumes"]["modified_hu"]["shape_zyx"][0] += 1
        self._write_manifest(package_dir, manifest)

        with self.assertRaisesRegex(ValueError, "grid shape"):
            validate_case_package(package_dir)

    def test_validator_rejects_missing_artifact(self):
        package_dir = self._copy_package("missing-artifact")
        manifest = self._read_manifest(package_dir)
        missing = package_dir / manifest["volumes"]["permitted_space"]["path"]
        missing.unlink()

        with self.assertRaisesRegex(ValueError, "missing artifact"):
            validate_case_package(package_dir)

    def test_validator_rejects_volume_payload_with_wrong_grid_byte_length(self):
        package_dir = self._copy_package("short-volume")
        manifest = self._read_manifest(package_dir)
        raw_path = package_dir / manifest["volumes"]["known_difference"]["path"]
        raw_path.write_bytes(raw_path.read_bytes()[:-1])

        with self.assertRaisesRegex(ValueError, "byte length"):
            validate_case_package(package_dir)

    def test_validator_rejects_unsafe_nostril_entry(self):
        package_dir = self._copy_package("unsafe-entry")
        manifest = self._read_manifest(package_dir)
        manifest["scope"]["T_model_from_scope_at_entry"][0][3] = 1000.0
        self._write_manifest(package_dir, manifest)

        with self.assertRaisesRegex(ValueError, "entry pose is unsafe"):
            validate_case_package(package_dir)

    def test_validator_rejects_nonrigid_scope_entry_transform(self):
        package_dir = self._copy_package("nonrigid-entry")
        manifest = self._read_manifest(package_dir)
        manifest["scope"]["T_model_from_scope_at_entry"][0][0] = 1.2
        self._write_manifest(package_dir, manifest)

        with self.assertRaisesRegex(ValueError, "right-handed rigid transform"):
            validate_case_package(package_dir)

    def test_validator_rejects_singular_voxel_transform(self):
        package_dir = self._copy_package("bad-affine")
        manifest = self._read_manifest(package_dir)
        manifest["coordinate_system"]["voxel_to_model_mm"][0][2] = 0.0
        self._write_manifest(package_dir, manifest)

        with self.assertRaisesRegex(ValueError, "invertible"):
            validate_case_package(package_dir)

    def test_validator_rejects_unmarked_source_provenance(self):
        package_dir = self._copy_package("unmarked-source")
        manifest = self._read_manifest(package_dir)
        del manifest["provenance"]["source_type"]
        self._write_manifest(package_dir, manifest)

        with self.assertRaisesRegex(ValueError, "source_type"):
            validate_case_package(package_dir)

    def test_validator_accepts_explicit_future_source_without_clinical_claim(self):
        package_dir = self._copy_package("explicit-source")
        manifest = self._read_manifest(package_dir)
        manifest["provenance"].update(
            {
                "source_type": "provided_dataset",
                "source_description": "Example external research dataset",
                "source_reference": "https://example.invalid/dataset",
                "demo_only": False,
                "real_patient_data": False,
            }
        )
        self._write_manifest(package_dir, manifest)

        result = validate_case_package(package_dir)

        self.assertEqual(result["status"], "valid")
        self.assertFalse(result["demo_only"])
        self.assertEqual(result["clinical_validation"], "not_assessed")

    def test_validator_accepts_mesh_only_source_with_optional_hu_and_tissue_masks(self):
        package_dir = self._copy_package("mesh-only-source")
        manifest = self._read_manifest(package_dir)
        for optional_volume in (
            "baseline_hu",
            "modified_hu",
            "baseline_tissue",
            "modified_tissue",
        ):
            optional_path = package_dir / manifest["volumes"][optional_volume]["path"]
            optional_path.unlink()
            del manifest["volumes"][optional_volume]
        for mesh in manifest["meshes"].values():
            del mesh["source_mask_volume"]
            del mesh["source_mask_sha256"]
        manifest["provenance"].update(
            {
                "source_type": "provided_dataset",
                "source_description": "Example segmented anatomy mesh package",
                "source_reference": "https://example.invalid/segmented-case",
                "demo_only": True,
                "real_patient_data": False,
            }
        )
        self._write_manifest(package_dir, manifest)

        result = validate_case_package(package_dir)

        self.assertEqual(result["status"], "valid")
        self.assertFalse(result["hu_available"])
        self.assertFalse(result["tissue_masks_available"])

    def test_validator_rejects_clinical_validation_claim(self):
        package_dir = self._copy_package("clinical-claim")
        manifest = self._read_manifest(package_dir)
        manifest["validation"]["clinical_validation"] = "validated"
        self._write_manifest(package_dir, manifest)

        with self.assertRaisesRegex(ValueError, "clinical_validation"):
            validate_case_package(package_dir)

    def test_validator_rejects_mesh_content_that_fails_hash(self):
        package_dir = self._copy_package("altered-mesh")
        manifest = self._read_manifest(package_dir)
        mesh_path = package_dir / manifest["meshes"]["baseline_anatomy"]["path"]
        mesh_path.write_text(mesh_path.read_text(encoding="ascii") + "\n# changed\n", encoding="ascii")

        with self.assertRaisesRegex(ValueError, "SHA-256"):
            validate_case_package(package_dir)


    def _package_with_mesh(self, name, vertices, faces):
        package_dir = self._copy_package(name)
        manifest = self._read_manifest(package_dir)
        spec = manifest["meshes"]["baseline_anatomy"]
        text = "\n".join(["v " + " ".join(map(str,v)) for v in vertices] +
                         ["f " + " ".join(map(str,f)) for f in faces]) + "\n"
        data = text.encode("ascii")
        (package_dir / spec["path"]).write_bytes(data)
        spec.update(sha256=hashlib.sha256(data).hexdigest(), bytes=len(data),
                    vertex_count=len(vertices), triangle_count=len(faces),
                    bounds_model_mm=[np.min(vertices,axis=0).tolist(), np.max(vertices,axis=0).tolist()])
        self._write_manifest(package_dir,manifest)
        return package_dir

    def test_validator_rejects_opposite_duplicate_triangles(self):
        package = self._package_with_mesh("duplicate-triangles",
            [(0,0,0),(1,0,0),(0,1,0)], [(1,2,3),(3,2,1)])
        with self.assertRaisesRegex(ValueError, "duplicate triangle"):
            validate_case_package(package)

    def test_validator_rejects_degenerate_triangles(self):
        package = self._package_with_mesh("degenerate-triangles",
            [(0,0,0),(1,0,0),(2,0,0),(0,0,1)],
            [(1,3,2),(1,2,4),(2,3,4),(3,1,4)])
        with self.assertRaisesRegex(ValueError, "degenerate triangle"):
            validate_case_package(package)

    def test_validator_rejects_inconsistent_edge_winding(self):
        package = self._package_with_mesh("inconsistent-winding",
            [(0,0,0),(1,0,0),(0,1,0),(0,0,1)],
            [(1,2,3),(1,2,4),(2,3,4),(3,1,4)])
        with self.assertRaisesRegex(ValueError, "inconsistent edge orientation"):
            validate_case_package(package)


if __name__ == "__main__":
    unittest.main()
