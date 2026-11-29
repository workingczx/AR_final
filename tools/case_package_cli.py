"""Generate/validate synthetic case-package v1 fixtures; not the Unity runtime loader."""

from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

from tools.case_support.case_package import (
    generate_synthetic_case_package,
    validate_case_package,
)


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    subparsers = parser.add_subparsers(dest="command", required=True)

    generate = subparsers.add_parser(
        "generate", help="create a deterministic synthetic package"
    )
    generate.add_argument(
        "--output", type=Path, required=True,
        help="new package directory outside Git or below ignored demo_output/",
    )

    validate = subparsers.add_parser(
        "validate", help="validate file, grid, transform, entry, and mesh structure"
    )
    validate.add_argument("package", type=Path, help="package directory containing case_package.json")

    args = parser.parse_args(argv)
    try:
        if args.command == "generate":
            output = generate_synthetic_case_package(args.output)
            result = validate_case_package(output)
            print(json.dumps({"package_dir": str(output), **result}, indent=2, sort_keys=True))
            return 0
        result = validate_case_package(args.package)
        print(json.dumps(result, indent=2, sort_keys=True))
        return 0
    except (OSError, ValueError) as exc:
        print(f"case-package error: {exc}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
