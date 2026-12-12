export default {
  async fetch(request, env) {
    const url = new URL(request.url);
    if (url.pathname === "/" || url.pathname === "") {
      return new Response("DeskPartner relay. Rooms: /room/<9-digit id>?role=host|view");
    }
    const m = url.pathname.match(/^\/room\/(\d{9})$/);
    if (!m) return new Response("not found", { status: 404 });
    if (request.headers.get("Upgrade") !== "websocket") {
      return new Response("expected websocket", { status: 426 });
    }
    const id = env.ROOMS.idFromName(m[1]);
    return env.ROOMS.get(id).fetch(request);
  }
};

// One Durable Object per device ID. It is a dumb byte pipe: TLS runs end to end
// between the two devices, so this object only ever sees ciphertext frames.
export class Room {
  constructor(state) {
    this.state = state;
    this.host = null;
    this.viewer = null;
    this.pending = [];
    this.pendingBytes = 0;
  }

  async fetch(request) {
    const url = new URL(request.url);
    const role = url.searchParams.get("role");
    if (role !== "host" && role !== "view") {
      return new Response("bad role", { status: 400 });
    }

    const pair = new WebSocketPair();
    const [client, server] = Object.values(pair);
    server.accept();
    this.attach(role, server);
    return new Response(null, { status: 101, webSocket: client });
  }

  attach(role, ws) {
    this.ensurePing();
    if (role === "host") {
      if (this.host && this.host.readyState === 1) {
        try { this.host.close(1013, "replaced"); } catch {}
      }
      this.host = ws;
      if (this.hostWaitTimer) { clearTimeout(this.hostWaitTimer); this.hostWaitTimer = null; }
      this.flushPending();
    } else {
      if (this.viewer && this.viewer.readyState === 1) {
        try { this.viewer.close(1013, "replaced"); } catch {}
      }
      this.viewer = ws;
      if (!this.host) {
        this.hostWaitTimer = setTimeout(() => {
          this.hostWaitTimer = null;
          if (!this.host && this.viewer === ws) {
            try { ws.close(1013, "host offline"); } catch {}
          }
        }, 15000);
      }
    }

    ws.addEventListener("message", (event) => {
      const peer = role === "host" ? this.viewer : this.host;
      if (peer && peer.readyState === 1) {
        try { peer.send(event.data); } catch {}
      } else if (role === "view") {
        // The viewer starts TLS immediately; hold its ClientHello until the
        // host joins, otherwise the handshake would lose its first flight.
        this.pending.push(event.data);
        this.pendingBytes += event.data.byteLength || 0;
        if (this.pendingBytes > 1024 * 1024) {
          try { ws.close(1013, "host offline"); } catch {}
        }
      }
    });

    const detach = () => {
      console.log("detach", role);
      if (role === "host") {
        if (this.host === ws) this.host = null;
        this.pending = [];
        this.pendingBytes = 0;
        if (this.viewer) {
          try { this.viewer.close(1000, "host left"); } catch {}
          this.viewer = null;
        }
      } else if (this.viewer === ws) {
        this.viewer = null;
        if (this.hostWaitTimer) { clearTimeout(this.hostWaitTimer); this.hostWaitTimer = null; }
      }
    };
    ws.addEventListener("close", detach);
    ws.addEventListener("error", detach);
    console.log("attach", role);
  }

  // A Durable Object can sit idle for minutes between connections. App-level
  // pings keep the sockets warm through edge timeouts and give both ends a
  // liveness signal; a failed send means the socket is dead, so drop it.
  ensurePing() {
    if (this.pingTimer) return;
    this.pingTimer = setInterval(() => {
      for (const side of ["host", "viewer"]) {
        const ws = this[side];
        if (!ws) continue;
        if (ws.readyState !== 1) { this[side] = null; continue; }
        try { ws.send("p"); } catch (e) { console.log("ping fail", side, String(e)); this[side] = null; }
      }
    }, 20000);
  }

  flushPending() {
    if (!this.host || this.host.readyState !== 1) return;
    for (const msg of this.pending) {
      try { this.host.send(msg); } catch {}
    }
    this.pending = [];
    this.pendingBytes = 0;
  }
}
