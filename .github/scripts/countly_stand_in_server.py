"""Answers every request the way a Countly server that accepts it does, for the tests that need a server to deliver to."""

import http.server
import json
import sys
import threading
from urllib.parse import parse_qsl, urlsplit

# With --record, GET answers with the query and form parameters of every other
# request received so far, as a JSON list of objects, and DELETE empties that list.
# Without it the server only answers, so suites that do not read requests back
# keep a server that holds no state and answers at once.
RECORD = "--record" in sys.argv[2:]
RECEIVED_PATH = "/stand-in/requests"
FORM_TYPE = "application/x-www-form-urlencoded"
received = []
received_lock = threading.Lock()


class Handler(http.server.BaseHTTPRequestHandler):
    """Answers {"result":"Success"} and, with --record, records each request."""

    def answer(self):
        """Reads the body, records the parameters when recording, sends the answer."""
        length = int(self.headers.get("Content-Length") or 0)
        body = self.rfile.read(length) if length else b""
        if not RECORD:
            self.send_json(b'{"result":"Success"}')
            return

        url = urlsplit(self.path)
        if url.path == RECEIVED_PATH:
            with received_lock:
                if self.command == "DELETE":
                    received.clear()
                self.send_json(json.dumps(received).encode("utf-8"))
            return

        params = dict(parse_qsl(url.query, keep_blank_values=True))
        if self.headers.get_content_type() == FORM_TYPE:
            form = body.decode("utf-8", "replace")
            params.update(parse_qsl(form, keep_blank_values=True))
        with received_lock:
            received.append(params)
        self.send_json(b'{"result":"Success"}')

    def send_json(self, body):
        """Sends HTTP 200 with a JSON body, which a recording server marks as not cacheable."""
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        if RECORD:
            self.send_header("Cache-Control", "no-store")
        self.end_headers()
        self.wfile.write(body)

    do_GET = answer
    do_POST = answer
    do_DELETE = answer

    def log_message(self, *args):
        """Keeps the job log free of a line per request."""


if __name__ == "__main__":
    http.server.ThreadingHTTPServer(("127.0.0.1", int(sys.argv[1])), Handler).serve_forever()
