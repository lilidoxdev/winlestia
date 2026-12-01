"""Regression tests for the top-edge hover reveal policy."""

import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from interaction import EdgeHoverGate, should_expand_top_peek


class EdgeHoverGateTests(unittest.TestCase):
    def test_initial_pointer_at_edge_does_not_trigger(self):
        gate = EdgeHoverGate()

        self.assertFalse(gate.update(True))
        self.assertFalse(gate.update(True))

    def test_first_hover_after_leaving_edge_triggers_once(self):
        gate = EdgeHoverGate()

        self.assertFalse(gate.update(False))
        self.assertTrue(gate.update(True))
        self.assertFalse(gate.update(True))

    def test_leaving_and_reentering_triggers_again(self):
        gate = EdgeHoverGate()
        gate.update(False)

        self.assertTrue(gate.update(True))
        self.assertFalse(gate.update(False))
        self.assertTrue(gate.update(True))


class TopPeekExpansionTests(unittest.TestCase):
    def test_intentional_hover_expands_dashboard(self):
        self.assertTrue(
            should_expand_top_peek(
                peek_only=True,
                pointer_inside=True,
                mouse_pressed=False,
                file_dragging=False,
                winjets_editing=False,
            )
        )

    def test_full_dashboard_is_not_reopened(self):
        self.assertFalse(
            should_expand_top_peek(
                peek_only=False,
                pointer_inside=True,
                mouse_pressed=False,
                file_dragging=False,
                winjets_editing=False,
            )
        )

    def test_click_drag_and_edit_mode_do_not_expand(self):
        for overrides in (
            {"mouse_pressed": True},
            {"file_dragging": True},
            {"winjets_editing": True},
            {"pointer_inside": False},
        ):
            state = {
                "peek_only": True,
                "pointer_inside": True,
                "mouse_pressed": False,
                "file_dragging": False,
                "winjets_editing": False,
            }
            state.update(overrides)
            with self.subTest(overrides=overrides):
                self.assertFalse(should_expand_top_peek(**state))


if __name__ == "__main__":
    unittest.main()
