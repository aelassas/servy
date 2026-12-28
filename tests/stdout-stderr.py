import time
import sys

ONE_MEGABYTE = 1024 * 1024
data = b'a' * ONE_MEGABYTE
data_err = b'b' * ONE_MEGABYTE

try:
    while True:
        try:
            # Flush each binary block before its text marker so redirected output stays in order.
            sys.stdout.buffer.write(data)
            sys.stdout.flush()
            print("Wrote 1MB to stdout", file=sys.stdout, flush=True)

            sys.stderr.buffer.write(data_err)
            sys.stderr.flush()
            print("Wrote 1MB to stderr", file=sys.stderr, flush=True)

        except Exception as e:
            print(f"An error occurred: {e}", file=sys.stderr)

        time.sleep(5)
except KeyboardInterrupt:
    print("\nGoodbye! Script terminated.", file=sys.stdout)
    sys.exit(0)
