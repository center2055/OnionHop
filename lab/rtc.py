"""A page that does what a video call does: it asks the browser for its own addresses (WebRTC). The page writes down what it found."""
import json
import threading
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

PAGE = """<!doctype html><title>lab</title><script>
(async () => {
  const q = new URLSearchParams(location.search), found = []; let perm = 'not asked';
  if (q.get('perm') === '1') { try { await navigator.mediaDevices.getUserMedia({audio: true}); perm = 'granted'; } catch (e) { perm = e.name; } }
  const pc = new RTCPeerConnection({iceServers: [{urls: 'stun:' + q.get('stun')}]});
  pc.onicecandidate = e => { if (e.candidate && e.candidate.candidate) found.push(e.candidate.candidate); };
  pc.createDataChannel('x');
  await pc.setLocalDescription(await pc.createOffer());
  await new Promise(done => setTimeout(done, 8000));
  await fetch('/result?case=' + q.get('case'), {method: 'POST', body: JSON.stringify({perm, found})});
})();
</script>"""


# Firefox gives a page a microphone without a question and without a device only with these settings in its profile.
FIREFOX = 'user_pref("media.navigator.permission.disabled", true);\nuser_pref("media.navigator.streams.fake", true);\nuser_pref("browser.shell.checkDefaultBrowser", false);\n'


class Handler(BaseHTTPRequestHandler):
    out = None

    def do_GET(self):
        body = PAGE.encode()
        self.send_response(200)
        self.send_header("Content-Type", "text/html")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_POST(self):
        data = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        with open(self.out, "a", encoding="utf-8") as file:
            file.write(json.dumps({"case": self.path.split("case=")[1], **data}) + "\n")
        self.send_response(204)
        self.end_headers()

    def log_message(self, *words):
        pass


def serve(port, out, background=False):
    Handler.out = out
    server = ThreadingHTTPServer(("127.0.0.1", port), Handler)
    if background:
        threading.Thread(target=server.serve_forever, daemon=True).start()
    else:
        server.serve_forever()


def result(out, case, own):
    """What the page knew. Addresses are compared here and never written into the report."""
    try:
        rows = [json.loads(line) for line in open(out, encoding="utf-8")]
    except OSError:
        rows = []
    row = next((r for r in rows if r["case"] == case), None)
    if row is None:
        return "the page did not report"
    kinds = {}
    for line in row["found"]:
        words = line.split()
        kinds[words[7]] = kinds.get(words[7], 0) + 1
    return f"microphone {row['perm']}, candidates {kinds or 'none'}, the page got the address of the real adapter: {'yes' if any(line.split()[4] == own for line in row['found']) else 'no'}"
