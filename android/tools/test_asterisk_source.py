"""Regression: asterisk must be available directly on the symbol keyboard."""
from pathlib import Path
import unittest


class Tests(unittest.TestCase):
    def test_direct_symbol_key(self):
        source = (Path(__file__).parents[1] / 'Meltype.Android/KeyboardService.cs').read_text(encoding='utf-8')
        rows = source.split('foreach (var row in _symbols ? new[] {', 1)[1].split('}', 1)[0]
        self.assertIn('*', rows, 'Asterisk is only available through the hidden extra-symbol menu')


if __name__ == '__main__':
    unittest.main()
