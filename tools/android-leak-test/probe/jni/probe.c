#include <arpa/inet.h>
#include <errno.h>
#include <fcntl.h>
#include <jni.h>
#include <netinet/in.h>
#include <poll.h>
#include <stdint.h>
#include <stdio.h>
#include <string.h>
#include <sys/socket.h>
#include <unistd.h>

static int set_nonblock(int fd) {
    int flags = fcntl(fd, F_GETFL, 0);
    if (flags < 0) return -1;
    return fcntl(fd, F_SETFL, flags | O_NONBLOCK);
}

static int bind_if_requested(int fd, const char *iface, char *errbuf, size_t errlen) {
    if (iface == NULL || iface[0] == '\0') return 0;
    if (setsockopt(fd, SOL_SOCKET, SO_BINDTODEVICE, iface, (socklen_t)(strlen(iface) + 1)) < 0) {
        snprintf(errbuf, errlen, "ERR:SO_BINDTODEVICE:%d:%s", errno, strerror(errno));
        return -1;
    }
    return 0;
}

JNIEXPORT jstring JNICALL
Java_com_vpnrouter_leakprobe_NativeProbe_probeSoBindTcp(
        JNIEnv *env, jclass clazz,
        jstring jIface, jstring jHost, jint port, jstring jPath, jint timeoutMs) {
    (void)clazz;
    const char *iface = jIface ? (*env)->GetStringUTFChars(env, jIface, NULL) : NULL;
    const char *host = (*env)->GetStringUTFChars(env, jHost, NULL);
    const char *path = (*env)->GetStringUTFChars(env, jPath, NULL);
    char result[192] = {0};

    int fd = socket(AF_INET, SOCK_STREAM, 0);
    if (fd < 0) {
        snprintf(result, sizeof(result), "ERR:socket:%d:%s", errno, strerror(errno));
        goto done;
    }

    if (bind_if_requested(fd, iface, result, sizeof(result)) < 0) {
        goto close_fd;
    }

    if (set_nonblock(fd) < 0) {
        snprintf(result, sizeof(result), "ERR:fcntl:%d", errno);
        goto close_fd;
    }

    struct sockaddr_in addr;
    memset(&addr, 0, sizeof(addr));
    addr.sin_family = AF_INET;
    addr.sin_port = htons((uint16_t)port);
    if (inet_pton(AF_INET, host, &addr.sin_addr) != 1) {
        snprintf(result, sizeof(result), "ERR:inet_pton");
        goto close_fd;
    }

    int rc = connect(fd, (struct sockaddr *)&addr, sizeof(addr));
    if (rc < 0 && errno != EINPROGRESS) {
        snprintf(result, sizeof(result), "ERR:connect:%d:%s", errno, strerror(errno));
        goto close_fd;
    }

    if (rc < 0) {
        struct pollfd pfd = { .fd = fd, .events = POLLOUT };
        int prc = poll(&pfd, 1, timeoutMs);
        if (prc == 0) {
            snprintf(result, sizeof(result), "ERR:connect_timeout");
            goto close_fd;
        }
        if (prc < 0) {
            snprintf(result, sizeof(result), "ERR:poll_connect:%d", errno);
            goto close_fd;
        }
        int so_err = 0;
        socklen_t len = sizeof(so_err);
        if (getsockopt(fd, SOL_SOCKET, SO_ERROR, &so_err, &len) < 0 || so_err != 0) {
            snprintf(result, sizeof(result), "ERR:so_error:%d:%s", so_err, strerror(so_err));
            goto close_fd;
        }
    }

    char req[256];
    int req_len = snprintf(
            req, sizeof(req),
            "GET %s HTTP/1.1\r\nHost: leakcheck.vpnrouter.test\r\nConnection: close\r\n\r\n",
            path);
    if (req_len <= 0 || req_len >= (int)sizeof(req)) {
        snprintf(result, sizeof(result), "ERR:req_too_long");
        goto close_fd;
    }

    int sent = 0;
    while (sent < req_len) {
        ssize_t n = send(fd, req + sent, (size_t)(req_len - sent), MSG_NOSIGNAL);
        if (n < 0) {
            if (errno == EAGAIN || errno == EWOULDBLOCK) {
                struct pollfd pfd = { .fd = fd, .events = POLLOUT };
                if (poll(&pfd, 1, timeoutMs) <= 0) {
                    snprintf(result, sizeof(result), "ERR:send_timeout");
                    goto close_fd;
                }
                continue;
            }
            snprintf(result, sizeof(result), "ERR:send:%d:%s", errno, strerror(errno));
            goto close_fd;
        }
        sent += (int)n;
    }

    char resp[512];
    int total = 0;
    while (total < (int)sizeof(resp) - 1) {
        struct pollfd pfd = { .fd = fd, .events = POLLIN };
        int prc = poll(&pfd, 1, timeoutMs);
        if (prc == 0) {
            if (total > 0) break;
            snprintf(result, sizeof(result), "ERR:recv_timeout");
            goto close_fd;
        }
        if (prc < 0) {
            snprintf(result, sizeof(result), "ERR:poll_recv:%d", errno);
            goto close_fd;
        }
        ssize_t n = recv(fd, resp + total, sizeof(resp) - 1 - (size_t)total, 0);
        if (n < 0) {
            if (errno == EAGAIN || errno == EWOULDBLOCK) continue;
            snprintf(result, sizeof(result), "ERR:recv:%d:%s", errno, strerror(errno));
            goto close_fd;
        }
        if (n == 0) break;
        total += (int)n;
        resp[total] = '\0';
        if (strstr(resp, "VPN_RELAY_OK") != NULL) break;
    }
    resp[total] = '\0';
    if (strstr(resp, "VPN_RELAY_OK") != NULL) {
        snprintf(result, sizeof(result), "OK");
    } else {
        snprintf(result, sizeof(result), "ERR:no_marker:%d", total);
    }

close_fd:
    close(fd);
done:
    if (iface) (*env)->ReleaseStringUTFChars(env, jIface, iface);
    (*env)->ReleaseStringUTFChars(env, jHost, host);
    (*env)->ReleaseStringUTFChars(env, jPath, path);
    return (*env)->NewStringUTF(env, result);
}

static int encode_dns_query(uint8_t *buf, size_t cap, const char *qname, uint16_t tid) {
    if (cap < 32) return -1;
    memset(buf, 0, 12);
    buf[0] = (uint8_t)(tid >> 8);
    buf[1] = (uint8_t)(tid & 0xff);
    buf[2] = 0x01; // RD=1
    buf[5] = 0x01; // QDCOUNT=1
    size_t pos = 12;
    const char *p = qname;
    while (*p) {
        const char *dot = strchr(p, '.');
        size_t len = dot ? (size_t)(dot - p) : strlen(p);
        if (len == 0 || len > 63 || pos + 1 + len + 5 > cap) return -1;
        buf[pos++] = (uint8_t)len;
        memcpy(buf + pos, p, len);
        pos += len;
        if (!dot) break;
        p = dot + 1;
    }
    buf[pos++] = 0;
    buf[pos++] = 0; buf[pos++] = 1; // QTYPE = A
    buf[pos++] = 0; buf[pos++] = 1; // QCLASS = IN
    return (int)pos;
}

static int parse_dns_a_answer(const uint8_t *buf, int len, uint16_t expected_tid, char *ip_out, size_t ip_cap) {
    if (len < 12) return -1;
    uint16_t tid = (uint16_t)((buf[0] << 8) | buf[1]);
    if (tid != expected_tid) return -1;
    uint16_t qdcount = (uint16_t)((buf[4] << 8) | buf[5]);
    uint16_t ancount = (uint16_t)((buf[6] << 8) | buf[7]);
    if (ancount == 0) return -1;
    int pos = 12;
    for (uint16_t q = 0; q < qdcount; q++) {
        while (pos < len) {
            uint8_t l = buf[pos];
            if (l == 0) { pos++; break; }
            if ((l & 0xC0) == 0xC0) { pos += 2; break; }
            pos += 1 + l;
        }
        pos += 4;
        if (pos > len) return -1;
    }
    for (uint16_t a = 0; a < ancount; a++) {
        if (pos >= len) return -1;
        if ((buf[pos] & 0xC0) == 0xC0) {
            pos += 2;
        } else {
            while (pos < len) {
                uint8_t l = buf[pos];
                if (l == 0) { pos++; break; }
                if ((l & 0xC0) == 0xC0) { pos += 2; break; }
                pos += 1 + l;
            }
        }
        if (pos + 10 > len) return -1;
        uint16_t rtype = (uint16_t)((buf[pos] << 8) | buf[pos + 1]);
        uint16_t rdlen = (uint16_t)((buf[pos + 8] << 8) | buf[pos + 9]);
        pos += 10;
        if (pos + rdlen > len) return -1;
        if (rtype == 1 && rdlen == 4) {
            snprintf(ip_out, ip_cap, "%u.%u.%u.%u", buf[pos], buf[pos + 1], buf[pos + 2], buf[pos + 3]);
            return 0;
        }
        pos += rdlen;
    }
    return -1;
}

JNIEXPORT jstring JNICALL
Java_com_vpnrouter_leakprobe_NativeProbe_probeUdpDns(
        JNIEnv *env, jclass clazz,
        jstring jIface, jstring jDnsIp, jint dnsPort, jstring jQname, jint timeoutMs) {
    (void)clazz;
    const char *iface = jIface ? (*env)->GetStringUTFChars(env, jIface, NULL) : NULL;
    const char *dnsIp = (*env)->GetStringUTFChars(env, jDnsIp, NULL);
    const char *qname = (*env)->GetStringUTFChars(env, jQname, NULL);
    char result[192] = {0};

    int fd = socket(AF_INET, SOCK_DGRAM, 0);
    if (fd < 0) {
        snprintf(result, sizeof(result), "ERR:socket:%d:%s", errno, strerror(errno));
        goto done;
    }

    if (bind_if_requested(fd, iface, result, sizeof(result)) < 0) {
        goto close_fd;
    }

    struct sockaddr_in addr;
    memset(&addr, 0, sizeof(addr));
    addr.sin_family = AF_INET;
    addr.sin_port = htons((uint16_t)dnsPort);
    if (inet_pton(AF_INET, dnsIp, &addr.sin_addr) != 1) {
        snprintf(result, sizeof(result), "ERR:inet_pton");
        goto close_fd;
    }

    uint8_t query[512];
    uint16_t tid = 0x4242;
    int qlen = encode_dns_query(query, sizeof(query), qname, tid);
    if (qlen < 0) {
        snprintf(result, sizeof(result), "ERR:encode_dns");
        goto close_fd;
    }

    ssize_t sent = sendto(fd, query, (size_t)qlen, 0, (struct sockaddr *)&addr, sizeof(addr));
    if (sent < 0) {
        snprintf(result, sizeof(result), "ERR:sendto:%d:%s", errno, strerror(errno));
        goto close_fd;
    }

    struct pollfd pfd = { .fd = fd, .events = POLLIN };
    int prc = poll(&pfd, 1, timeoutMs);
    if (prc == 0) {
        snprintf(result, sizeof(result), "ERR:dns_timeout");
        goto close_fd;
    }
    if (prc < 0) {
        snprintf(result, sizeof(result), "ERR:poll_dns:%d", errno);
        goto close_fd;
    }

    uint8_t resp[512];
    ssize_t rlen = recvfrom(fd, resp, sizeof(resp), 0, NULL, NULL);
    if (rlen < 0) {
        snprintf(result, sizeof(result), "ERR:recvfrom:%d:%s", errno, strerror(errno));
        goto close_fd;
    }

    char ip[32] = {0};
    if (parse_dns_a_answer(resp, (int)rlen, tid, ip, sizeof(ip)) == 0) {
        snprintf(result, sizeof(result), "OK:%s", ip);
    } else {
        snprintf(result, sizeof(result), "ERR:no_a_record:%d", (int)rlen);
    }

close_fd:
    close(fd);
done:
    if (iface) (*env)->ReleaseStringUTFChars(env, jIface, iface);
    (*env)->ReleaseStringUTFChars(env, jDnsIp, dnsIp);
    (*env)->ReleaseStringUTFChars(env, jQname, qname);
    return (*env)->NewStringUTF(env, result);
}
