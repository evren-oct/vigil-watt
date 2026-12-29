"""御斧前缀取自 Octans #142 并补零，其余均为合成帧。"""
import unittest
from vendor_replay import CATALOG, replay


class ReplayTests(unittest.TestCase):
    def test_r87(self):
        def parse(prefix):
            return replay("ROYALAXE R87", "25A7:2420", "0001:0006", bytes.fromhex(prefix).ljust(65, b"\0"))
        self.assertEqual(parse("00015A00010001")["candidatePercent"], 90)
        self.assertEqual(parse("00015F01010001")["candidateState"], "charging")
        self.assertEqual(parse("00015F03010001")["candidateState"], "unknown")
        for prefix in ["00005500000000", "000000", "00015F01010000", "00016501010001"]:
            self.assertIsNone(parse(prefix))

    def test_collections(self):
        for r in CATALOG["replay"]:
            args = r["model"], r["ids"][0], r["usage"][0]
            data = bytearray.fromhex(r["prefix"]).ljust(r["size"], b"\0")
            for k, v in r.get("checks", {}).items():
                data[int(k)] = v
            data[r["level"]] = 77
            previous = bytes.fromhex("0B14000001").ljust(64, b"\0")
            self.assertEqual(replay(*args, data, previous)["candidatePercent"], 77)
            self.assertIsNone(replay(*args, data[:-1], previous))
            self.assertIsNone(replay(*args[:2], "0001:0002", data, previous))
            if "before" in r:
                self.assertIsNone(replay(*args, data))
                self.assertIsNone(replay(*args, data, previous[:4] + bytes(60)))
            data[0] ^= 1
            self.assertIsNone(replay(*args, data, previous))

    def test_reference_only(self):
        for entry in CATALOG["reference"]:
            self.assertIn(entry["source"], CATALOG["sources"])
            self.assertIsNone(replay(entry["model"], entry["ids"][0], "FF60:0061", bytes(33)))


if __name__ == "__main__":
    unittest.main()
