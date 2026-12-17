import io
import csv
import unittest

from tools.controller_report import report


class ControllerReportTests(unittest.TestCase):
    def test_paired_positions_quaternion_sign_and_dropouts(self):
        data = []
        for i in range(12):
            sign = (-1)**i
            data.append(f"I Unity: AR_FILTER,{i/20},OneEuro,0,visual,1,0,0,0,"
                        f"{sign*.001},0,0,0,0,0,{sign},{sign*.0003},0,0,0,0,0,1")
        data.extend(["AR_FILTER,0.6,OneEuro,0,visual,0,0,0,0",
                     "AR_FILTER,0.7,Raw,0,visual,0,0,0,0",
                     "AR_FILTER,0.8,Raw,0,visual,1,0,0,0,NaN"])
        out = io.StringIO()
        self.assertTrue(report(data, out))
        first, second = csv.DictReader(io.StringIO(out.getvalue()))
        self.assertEqual(first["lost_samples"], "1")
        self.assertEqual(float(first["raw_mm"]), 1.)
        self.assertEqual(float(first["display_mm"]), .3)
        self.assertEqual(float(first["raw_deg"]), 0.)
        self.assertEqual(second["display_mm"], "")

    def test_no_samples(self):
        self.assertFalse(report(["I Unity: AR_TRACK,1"], io.StringIO()))
