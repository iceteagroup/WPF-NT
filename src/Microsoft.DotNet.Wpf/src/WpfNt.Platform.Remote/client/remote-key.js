// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.
//
// The key that binds a session to this browser (docs/REMOTE.md, "Security"), for the display client
// (wpf-nt-remote.js), imported by it.
//
// - A new session: an ECDSA P-256 key pair made with Web Crypto, its private key not extractable (script can use it,
//   not read it). The public key goes with the hello; the application binds the session to it and never replaces it.
// - The key is kept in IndexedDB ("wpf-nt-remote", store "keys") under a random id that this tab keeps in sessionStorage, so
//   a reload signs with it again; a reload also starts a higher epoch, so that nothing of the previous page counts.
// - Every message is sent as "{epoch}.{sequence}.{signature}\n{json}": the signature (r||s, base64url) is of
//   "{session}.{epoch}.{sequence}", the session's id (made with the key, sent with it in the hello) and the counter,
//   not of the message: it costs the same for an acknowledgement and a large upload (TLS protects the content). Each
//   counter is accepted once by the application. Signing is asynchronous: the messages are signed one after the other,
//   in a queue, and go out in that order.
// - Without IndexedDB (some private modes) the key lives in memory: the session works, a reload starts a new one.

const DB_NAME = 'wpf-nt-remote';
const STORE = 'keys';
// Keys not used for this long are deleted when a new one is made.
const MAX_AGE = 30 * 24 * 60 * 60 * 1000;

/** The sequence of the page's leave, signed ahead of time: above any other, so it is the last of its epoch. */
export const LEAVE_SEQUENCE = 2 ** 50;

/** Whether the page signs its messages: "required" (the default), "optional" or "off", as its server says. */
export function policy() {
  return document.documentElement.dataset.clientKey || 'required';
}

/** Whether the browser can make the key: Web Crypto exists only in secure contexts (HTTPS, localhost). */
export function supported() {
  return !!(window.isSecureContext && window.crypto && window.crypto.subtle && window.TextEncoder);
}

function base64Url(bytes) {
  let binary = '';
  for (let i = 0; i < bytes.length; i++) {
    binary += String.fromCharCode(bytes[i]);
  }

  return btoa(binary).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}

function randomId() {
  return base64Url(crypto.getRandomValues(new Uint8Array(16)));
}

function openDatabase() {
  return new Promise((resolve, reject) => {
    if (!window.indexedDB) {
      reject(new Error('no IndexedDB'));
      return;
    }

    const open = indexedDB.open(DB_NAME, 1);
    open.onupgradeneeded = () => open.result.createObjectStore(STORE);
    open.onsuccess = () => resolve(open.result);
    open.onerror = () => reject(open.error);
    open.onblocked = () => reject(new Error('IndexedDB is blocked'));
  });
}

// One request in a transaction of the store; resolves when the transaction is done.
function request(db, mode, make) {
  return new Promise((resolve, reject) => {
    const transaction = db.transaction(STORE, mode);
    const req = make(transaction.objectStore(STORE));
    transaction.oncomplete = () => resolve(req ? req.result : undefined);
    transaction.onerror = () => reject(transaction.error);
    transaction.onabort = () => reject(transaction.error);
  });
}

// Deletes the keys of tabs not used for MAX_AGE (closed tabs leave theirs behind).
function prune(db) {
  return new Promise((resolve) => {
    const transaction = db.transaction(STORE, 'readwrite');
    const cursor = transaction.objectStore(STORE).openCursor();
    const oldest = Date.now() - MAX_AGE;
    cursor.onsuccess = () => {
      const current = cursor.result;
      if (current) {
        if (!current.value || !(current.value.used >= oldest)) {
          current.delete();
        }

        current.continue();
      }
    };
    transaction.oncomplete = () => resolve();
    transaction.onerror = () => resolve();
    transaction.onabort = () => resolve();
  });
}

/** The key of this tab's session; storageName: the sessionStorage item with the id of its record. */
export class ClientKey {
  constructor(storageName) {
    this.storageName = storageName;
    this.state = null;   // { id (null: not stored), record: { privateKey, jwk, sid, epoch, used }, sequence }
    this.queue = Promise.resolve();
    this.encoder = window.TextEncoder ? new TextEncoder() : null;
  }

  /** Whether the messages are signed. */
  get active() {
    return this.state !== null;
  }

  /** The id of the session the key signs for, as the hello carries it, or null. */
  get sid() {
    return this.state ? this.state.record.sid : null;
  }

  /** The public key, as the hello carries it ({ kty, crv, x, y }), or null. */
  get jwk() {
    return this.state ? this.state.record.jwk : null;
  }

  /**
   * Opens this tab's key (a reload: with a higher epoch) or makes a new one. Resolves to true when the key is new (the
   * page then starts a new session), false when it is the tab's own or there is none (keys off, no Web Crypto).
   */
  async open() {
    this.state = null;
    if (policy() === 'off' || !supported()) {
      return false;
    }

    const db = await openDatabase().catch(() => null);
    try {
      const id = sessionStorage.getItem(this.storageName);
      if (db && id) {
        const record = await request(db, 'readonly', (store) => store.get(id)).catch(() => null);
        if (record && record.privateKey && record.jwk && record.sid) {
          // A new instance of the page: a higher epoch, also when the clock went back.
          record.epoch = Math.max(Date.now(), (record.epoch || 0) + 1);
          record.used = Date.now();
          await request(db, 'readwrite', (store) => store.put(record, id)).catch(() => {});
          this.state = { id, record, sequence: 0 };
          return false;
        }
      }

      const pair = await crypto.subtle.generateKey({ name: 'ECDSA', namedCurve: 'P-256' }, false, ['sign', 'verify']);
      const jwk = await crypto.subtle.exportKey('jwk', pair.publicKey);
      const now = Date.now();
      const record = { privateKey: pair.privateKey, jwk: { kty: jwk.kty, crv: jwk.crv, x: jwk.x, y: jwk.y }, sid: randomId(), epoch: now, used: now };
      let stored = null;
      if (db) {
        const newId = randomId();
        try {
          await request(db, 'readwrite', (store) => store.put(record, newId));
          stored = newId;
          await prune(db);
        } catch {
          // In memory only: a reload starts a new session.
        }
      }

      if (stored) {
        sessionStorage.setItem(this.storageName, stored);
      } else {
        sessionStorage.removeItem(this.storageName);
      }

      this.state = { id: stored, record, sequence: 0 };
      return true;
    } finally {
      db?.close();
    }
  }

  /** A page restored from the back/forward cache is a new instance: a higher epoch (its leave used the old one up). */
  renew() {
    const run = async () => {
      if (!this.state) {
        return;
      }

      const record = this.state.record;
      record.epoch = Math.max(Date.now(), record.epoch + 1);
      record.used = Date.now();
      this.state.sequence = 0;
      await this.save();
    };
    this.queue = this.queue.then(run, run);
    return this.queue;
  }

  /** Signs a message (its counter: the next sequence); resolves to the text to send. In the order called. */
  sign(json) {
    return this.enqueue(json, null);
  }

  /** Signs the page's leave ahead of time, with LEAVE_SEQUENCE of the current epoch. */
  presign(json) {
    return this.enqueue(json, LEAVE_SEQUENCE);
  }

  enqueue(json, sequence) {
    const run = async () => {
      const state = this.state;
      if (!state) {
        return json;
      }

      const counter = `${state.record.epoch}.${sequence ?? state.sequence++}`;
      const signature = await crypto.subtle.sign({ name: 'ECDSA', hash: 'SHA-256' }, state.record.privateKey, this.encoder.encode(`${state.record.sid}.${counter}`));
      return `${counter}.${base64Url(new Uint8Array(signature))}\n${json}`;
    };
    const result = this.queue.then(run, run);
    this.queue = result.catch(() => {});
    return result;
  }

  async save() {
    const state = this.state;
    if (!state || !state.id) {
      return;
    }

    const db = await openDatabase().catch(() => null);
    if (db) {
      await request(db, 'readwrite', (store) => store.put(state.record, state.id)).catch(() => {});
      db.close();
    }
  }

  /** Forgets the key: its record and this tab's id of it (the session ended, or refused it). */
  async forget() {
    const id = this.state ? this.state.id : sessionStorage.getItem(this.storageName);
    this.state = null;
    sessionStorage.removeItem(this.storageName);
    if (id && window.indexedDB) {
      const db = await openDatabase().catch(() => null);
      if (db) {
        await request(db, 'readwrite', (store) => store.delete(id)).catch(() => {});
        db.close();
      }
    }
  }
}
