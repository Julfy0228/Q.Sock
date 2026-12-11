FROM mcr.microsoft.com/dotnet/runtime-deps:10.0
WORKDIR /qsock
COPY --from=qsock-release . .
COPY --from=qsock-release --chmod=0755 /Q.Sock.Server .
COPY --from=qsock-server-plugin . ./Plugins/
ENTRYPOINT ["/qsock/Q.Sock.Server"]
