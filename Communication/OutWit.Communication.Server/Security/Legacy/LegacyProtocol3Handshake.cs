using System;
using System.Security.Cryptography;
using OutWit.Communication.Interfaces;
using OutWit.Communication.Model;
using OutWit.Communication.Requests;
using OutWit.Communication.Responses;

namespace OutWit.Communication.Server.Security.Legacy
{
    /// <summary>
    /// The protocol-3 initialization, as a 3.x server answered it, for the <c>legacy-3</c>
    /// provider (PROTOCOL-4.md, section 5). Two corrections, neither visible on the wire: a
    /// client key that does not parse refuses the handshake instead of sending the session key
    /// unencrypted, and a plain 3.x client is accepted only by a server that accepts plain
    /// clients (and an encrypting one only by a server that encrypts).
    /// </summary>
    internal static class LegacyProtocol3Handshake
    {
        #region Constants

        private const int MASTER_KEY_SIZE = 32;

        private const int SALT_SIZE = 16;

        #endregion

        #region Functions

        /// <summary>
        /// Answers a protocol-3 initialization request.
        /// </summary>
        public static LegacyHandshakeResult Accept(byte[] data, IMessageSerializer serializer, bool acceptsEncrypted, bool acceptsPlain)
        {
            var request = TryRead(data, serializer);
            if (request == null)
                return Refuse(serializer, null, $"Cannot read the initialization request; the server speaks protocol {WitProtocol.VERSION}");

            if (request.ProtocolVersion != WitProtocol.LEGACY_VERSION)
                return Refuse(serializer, request,
                    $"Protocol mismatch: client {request.ProtocolVersion}, server {WitProtocol.VERSION} (accepts {WitProtocol.LEGACY_VERSION})");

            bool plainClient = request.PublicKey == null || request.PublicKey.Length <= 1;

            if (plainClient)
            {
                if (!acceptsPlain)
                    return Refuse(serializer, null, "This server requires encryption");

                var plainResponse = new WitResponseInitialization
                {
                    SymmetricKey = new byte[] { 0 },
                    Vector = new byte[] { 0 },
                    ProtocolVersion = WitProtocol.LEGACY_VERSION
                };

                return new LegacyHandshakeResult(serializer.Serialize(plainResponse), SecureSessionLegacy3.Plain(), null);
            }

            var clientKey = request.PublicKey!.ToRsaParameters();
            if (clientKey == null)
                return Refuse(serializer, null, "The client offered no usable RSA key");

            if (!acceptsEncrypted)
                return Refuse(serializer, request, "This server does not use encryption");

            byte[] masterKey = RandomNumberGenerator.GetBytes(MASTER_KEY_SIZE);
            byte[] salt = RandomNumberGenerator.GetBytes(SALT_SIZE);

            var response = new WitResponseInitialization
            {
                SymmetricKey = masterKey,
                Vector = salt,
                ProtocolVersion = WitProtocol.LEGACY_VERSION
            };

            byte[] reply = serializer.Serialize(response).EncryptRsa(clientKey);
            var session = SecureSessionLegacy3.Encrypted(masterKey, salt);
            Array.Clear(masterKey, 0, masterKey.Length);

            return new LegacyHandshakeResult(reply, session, null);
        }

        /// <summary>
        /// Refuses a protocol-3 client on a server that does not accept protocol 3, in a form a
        /// 3.x client can read: encrypted to its RSA key when it offered one.
        /// </summary>
        public static LegacyHandshakeResult RefuseUpgrade(byte[] data, IMessageSerializer serializer)
        {
            return Refuse(serializer, TryRead(data, serializer),
                $"The server speaks protocol {WitProtocol.VERSION}; update the client to WitRPC {WitProtocol.VERSION}");
        }

        #endregion

        #region Tools

        private static WitRequestInitialization? TryRead(byte[] data, IMessageSerializer serializer)
        {
            try
            {
                return serializer.Deserialize<WitRequestInitialization>(data);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static LegacyHandshakeResult Refuse(IMessageSerializer serializer, WitRequestInitialization? request, string reason)
        {
            byte[] reply = serializer.Serialize(new WitResponseInitialization
            {
                ProtocolVersion = WitProtocol.VERSION,
                ErrorMessage = reason
            });

            var clientKey = request?.PublicKey?.ToRsaParameters();
            if (clientKey != null)
            {
                try
                {
                    reply = reply.EncryptRsa(clientKey);
                }
                catch (CryptographicException)
                {
                    // An unusable key: the plain refusal is all the client gets.
                }
            }

            return new LegacyHandshakeResult(reply, null, reason);
        }

        #endregion
    }
}
