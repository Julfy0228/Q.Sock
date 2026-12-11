#!/bin/sh
set -eu

if [ ! -s /tls/ca.crt ] || [ ! -s /tls/server.crt ] || [ ! -s /tls/server.key ]; then
    workdir=$(mktemp -d)
    trap 'rm -rf "$workdir"' EXIT
    openssl req -x509 -newkey rsa:2048 -nodes -days 365 -sha256 -subj '/CN=Q.Sock Moodle Test CA' \
        -addext 'basicConstraints=critical,CA:TRUE' -addext 'keyUsage=critical,keyCertSign,cRLSign' \
        -keyout "$workdir/ca.key" -out "$workdir/ca.crt"
    openssl req -new -newkey rsa:2048 -nodes -sha256 -subj '/CN=localhost' \
        -keyout "$workdir/server.key" -out "$workdir/server.csr"
    printf 'subjectAltName=DNS:localhost,DNS:qsock\nbasicConstraints=critical,CA:FALSE\nextendedKeyUsage=serverAuth\n' \
        > "$workdir/extensions"
    openssl x509 -req -in "$workdir/server.csr" -CA "$workdir/ca.crt" -CAkey "$workdir/ca.key" \
        -CAcreateserial -days 365 -sha256 -extfile "$workdir/extensions" -out "$workdir/server.crt"
    cp "$workdir/ca.crt" "$workdir/server.crt" "$workdir/server.key" /tls/
fi
