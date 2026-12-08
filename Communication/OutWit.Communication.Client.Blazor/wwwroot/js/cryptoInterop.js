// WitRPC Crypto Interop for Blazor WebAssembly
// AES-256-GCM records through the Web Crypto API (WitRPC protocol 4). The post-quantum handshake
// runs in managed code; only the record cipher is here, because .NET's AesGcm is not available
// in the browser.
//
// Stateless by design: the key travels with every call, so several WitRPC connections opened by
// the same app never share browser state. The caller owns the nonce (a counter) and the
// associated data; Web Crypto appends the 16-byte tag to the ciphertext.

window.cryptoInterop = {
    _uint8ToBase64(bytes) {
        const CHUNK = 0x8000;
        let binary = '';
        for (let i = 0; i < bytes.length; i += CHUNK) {
            binary += String.fromCharCode.apply(null, bytes.subarray(i, i + CHUNK));
        }
        return btoa(binary);
    },

    _base64ToUint8(base64) {
        return Uint8Array.from(atob(base64), c => c.charCodeAt(0));
    },

    async encryptAesGcm(base64Key, base64Nonce, base64Aad, base64Data) {
        const key = await window.crypto.subtle.importKey(
            "raw", this._base64ToUint8(base64Key), { name: "AES-GCM" }, false, ["encrypt"]);

        const encrypted = await window.crypto.subtle.encrypt(
            { name: "AES-GCM", iv: this._base64ToUint8(base64Nonce), additionalData: this._base64ToUint8(base64Aad), tagLength: 128 },
            key, this._base64ToUint8(base64Data));

        return this._uint8ToBase64(new Uint8Array(encrypted));
    },

    async decryptAesGcm(base64Key, base64Nonce, base64Aad, base64Data) {
        const key = await window.crypto.subtle.importKey(
            "raw", this._base64ToUint8(base64Key), { name: "AES-GCM" }, false, ["decrypt"]);

        const decrypted = await window.crypto.subtle.decrypt(
            { name: "AES-GCM", iv: this._base64ToUint8(base64Nonce), additionalData: this._base64ToUint8(base64Aad), tagLength: 128 },
            key, this._base64ToUint8(base64Data));

        return this._uint8ToBase64(new Uint8Array(decrypted));
    }
};
