import json
import tempfile
import threading
import unittest
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from unittest.mock import patch
from urllib.error import HTTPError
from urllib.request import Request, urlopen

from server import list as listing


class ListingTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.enterContext(patch.multiple(listing, STORE=Path(temp.name) / "servers.json", servers={}, hits={}))
        server = listing.ThreadingHTTPServer(("127.0.0.1", 0), listing.Handler)
        self.addCleanup(server.server_close)
        self.addCleanup(server.shutdown)
        threading.Thread(target=server.serve_forever, daemon=True).start()
        self.base = f"http://127.0.0.1:{server.server_port}/megabonk/"

    def call(self, route, body=None):
        data = json.dumps(body).encode() if body is not None else None
        with urlopen(Request(self.base + route, data=data), timeout=5) as response:
            return json.load(response)

    def announce(self, index):
        row = dict(lobby=str(0x0184000000000001 + index), name="Test 💀", version="1.04",
                   host="76561198000000000", players=1, build=21750826, phase="run", ping=33)
        self.assertTrue(self.call("announce", row)["ok"])
        return row["lobby"]

    def test_concurrent_announcements_and_leaves(self):
        with ThreadPoolExecutor(max_workers=4) as pool:
            ids = set(pool.map(self.announce, range(8)))
            rows = self.call("list")["servers"]
            self.assertEqual(ids, {row["lobby"] for row in rows})
            self.assertEqual("Test 💀", rows[0]["name"])
            self.assertEqual("run", rows[0]["phase"])
            self.assertNotIn("seen", rows[0])
            list(pool.map(lambda lobby: self.call("leave", {"lobby": lobby}), ids))
        self.assertEqual([], self.call("list")["servers"])
        self.assertEqual([], json.loads(listing.STORE.read_text()))

    def test_expiry_and_invalid_requests(self):
        self.announce(0)
        now = listing.time.time()
        with patch.object(listing.time, "time", return_value=now + listing.TTL + 1):
            self.assertEqual([], self.call("list")["servers"])
        for invalid in ([], {"lobby": 1}, {"lobby": 2**65 + 0x0184000000000001}):
            with self.assertRaises(HTTPError) as error:
                self.call("announce", invalid)
            self.assertEqual(400, error.exception.code)
            error.exception.close()
