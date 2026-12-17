"""Compare paired raw and displayed world-tip poses in stationary AR_FILTER logcat captures."""
import argparse
import csv
import math
import sys


def runs(lines):
    """Split on mode, mount, time gap or restart. A dropout has no coordinates."""
    key = last = None
    samples = []
    for line in lines:
        if "AR_FILTER," not in line:
            continue
        row = line.split("AR_FILTER,", 1)[1].strip().split(",")
        try:
            time = float(row[0])
            config = tuple(row[1:4])
            if not math.isfinite(time) or row[4] not in ("0", "1"):
                continue
            pose = None
            if row[4] == "1":
                pose = tuple(map(float, row[8:22]))
                if len(pose) != 14 or not all(map(math.isfinite, pose)):
                    continue
                if any(abs(math.hypot(*q) - 1) > .002 for q in (pose[3:7], pose[10:])):
                    continue
        except (ValueError, IndexError):
            continue
        if samples and (config != key or time <= last or time - last > .5):
            yield key, samples
            samples = []
        key, last = config, time
        samples.append((time, pose))
    if samples:
        yield key, samples


def jitter(poses):
    """3-D RMS distance to centroid and angular RMS about a sign-aligned mean."""
    n = len(poses)
    center = [sum(axis) / n for axis in zip(*(p[:3] for p in poses))]
    position = math.sqrt(sum(math.dist(p[:3], center)**2 for p in poses) / n)
    mean = [0.] * 4
    ref = poses[0][3:]
    for pose in poses:
        q = pose[3:]
        sign = 1 if sum(x*y for x, y in zip(q, ref)) >= 0 else -1
        for i, x in enumerate(q):
            mean[i] += sign * x
    length = math.hypot(*mean)
    mean = [x / length for x in mean]
    angles = []
    for pose in poses:
        q = pose[3:]
        cosine = abs(sum(x*y for x, y in zip(q, mean))) / math.hypot(*q)
        angles.append(2 * math.acos(min(1., cosine)))
    return position * 1000, math.degrees(math.sqrt(sum(x*x for x in angles) / n))


def report(lines, output):
    writer = csv.writer(output)
    writer.writerow(["mode", "lead", "mount", "start_s", "duration_s", "samples",
                     "lost_samples", "raw_mm", "display_mm", "raw_deg", "display_deg"])
    found = False
    for key, samples in runs(lines):
        found = True
        valid = [pose for _, pose in samples if pose is not None]
        metrics = [""] * 4
        if len(valid) >= 10:
            a, b = jitter([p[:7] for p in valid])
            c, d = jitter([p[7:] for p in valid])
            metrics = [f"{x:.4f}" for x in (a, c, b, d)]
        writer.writerow([*key, round(samples[0][0], 3),
                         round(samples[-1][0] - samples[0][0], 3),
                         len(samples), len(samples) - len(valid), *metrics])
    return found


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("capture", type=argparse.FileType("r", errors="replace"),
                        help="Logcat text file or - for stdin")
    if not report(parser.parse_args().capture, sys.stdout):
        parser.error("No AR_FILTER samples. Confirm a tool fit, close Fit tool and capture again.")
