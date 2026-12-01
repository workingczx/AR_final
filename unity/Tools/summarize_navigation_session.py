"""Summarize a V3 app CSV without treating the output as a participant study."""
import argparse
import csv
import json
from pathlib import Path
from statistics import mean


def summarize(path):
    groups = {}
    with path.open(newline='') as stream:
        for row in csv.DictReader(stream):
            group = groups.setdefault((row['mode'],row['anatomy_display']),[])
            group.append(row)
    if not groups:
        raise ValueError('The recording contains no data rows')
    result = []
    for (mode, display), rows in sorted(groups.items()):
        requests = [row['motion_accepted'].lower() for row in rows if row['motion_accepted']]
        times = [float(row['frame_time_ms']) for row in rows if row['frame_time_ms']]
        insertion = [float(row['insertion_mm']) for row in rows if row['insertion_mm']]
        result.append(dict(mode=mode,display=display,sampled_rows=len(rows),
                           requests_logged=len(requests),accepted_rows=requests.count('true'),
                           rejected_rows=requests.count('false'),
                           greatest_entry_axis_depth_mm=max(insertion, default=None),
                           mean_sampled_frame_ms=round(mean(times),3) if times else None))
    return {'groups':result,'note':'Frame times are sampled; mode results are descriptive, not a controlled comparison.'}


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('csv',type=Path)
    print(json.dumps(summarize(p.parse_args().csv),indent=2))
