"""Where things are, for the programs in Python. The same rule as in work.sh."""
import os
from pathlib import Path
project = Path(__file__).resolve().parent
work = Path(os.environ.get('WORK') or project / '.work')
copy = work / 'source'
