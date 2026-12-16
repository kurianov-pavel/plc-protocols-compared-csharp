# Builds ab_server, the Allen-Bradley PLC simulator that ships with the libplctag sources.
# There is no official image for it, so it is compiled here from a pinned release.
FROM alpine:3.20 AS build
ARG LIBPLCTAG_VERSION=v2.7.2
RUN apk add --no-cache build-base cmake git linux-headers
RUN git clone --depth 1 --branch ${LIBPLCTAG_VERSION} https://github.com/libplctag/libplctag.git /src
WORKDIR /src/build
RUN cmake .. -DCMAKE_BUILD_TYPE=Release && cmake --build . --target ab_server -j
RUN find /src/build -name ab_server -type f -exec cp {} /ab_server \;

FROM alpine:3.20
COPY --from=build /ab_server /usr/local/bin/ab_server
COPY start.sh /usr/local/bin/start.sh
RUN chmod +x /usr/local/bin/start.sh
EXPOSE 44818
ENTRYPOINT ["/usr/local/bin/start.sh"]
