import time
import sys

try:
    while True:
        print("Hello, World!", flush=True)
        time.sleep(5)
except KeyboardInterrupt:
    # Treat Ctrl+C as a normal stop so the wrapper sees a successful exit.
    print("\nGoodbye! Script terminated.")
    sys.exit(0)
