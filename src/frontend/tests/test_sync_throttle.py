"""Limitation des synchronisations de surface : contournée seulement pendant une animation (drapeau live)."""
import sys, unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from sync_throttle import delay_ms, INTERVAL_MS


class SyncThrottleTests(unittest.TestCase):
    def test_throttled_by_default(self):
        self.assertEqual(delay_ms(10.0, now=10.010), INTERVAL_MS - 10)

    def test_elapsed_interval_is_immediate(self):
        self.assertEqual(delay_ms(10.0, now=11.0), 0)

    def test_live_bypasses_throttle(self):
        self.assertEqual(delay_ms(10.0, now=10.001, live=True), 0)

    def test_bridge_exposes_live_slot(self):
        import bridge_theme

        self.assertTrue(hasattr(bridge_theme.ThemeMixin, 'setSurfaceLive'))


if __name__ == '__main__':
    unittest.main()
