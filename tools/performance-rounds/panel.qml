pragma ComponentBehavior: Bound
import QtQuick
import Quickshell
import Quickshell.Io
import "plugin" as Plugin

// A private protocol only for the controller. The actual daemon is started and
// driven by the unmodified Service, RemoteClient and BarPanel of the package.
ShellRoot {
    id: root
    Plugin.Service { id: svc }
    Plugin.BarPanel { id: panel; service: svc }
    PanelWindow {
        id: surface
        anchors { left: true; top: true }
        implicitWidth: 444
        implicitHeight: 680
        Rectangle { id: canvas; anchors.fill: parent; color: "#222222" }
        Component.onCompleted: panel.contentRoot.parent = canvas
    }
    property bool stopping: false
    function microphone(item) {
        if (item.objectName === "bar-hold-mic") return item
        for (let i = 0; i < item.children.length; ++i) {
            const button = microphone(item.children[i])
            if (button) return button
        }
        return null
    }
    Connections {
        target: svc
        function onRunningChanged() {
            if (root.stopping && !svc.running)
                Qt.callLater(Qt.quit)
        }
    }
    SocketServer {
        path: Quickshell.env("XDG_RUNTIME_DIR") + "/observer.sock"
        active: true
        handler: Socket {
            id: peer
            property bool hello: false
            readonly property var mic: panel.activeView ? root.microphone(panel.contentRoot) : null
            readonly property bool usable: hello && panel.activeView && panel.win.visible && surface.visible
                && !!mic && mic.visible && mic.enabled && mic.width > 0 && mic.height > 0
            readonly property bool recording: usable && mic.recording
            readonly property var tile: svc.client.first("TileWindow")
            readonly property var reply: tile && tile.visible && svc.captureReady
                && !svc.client.concealed && !svc.client.nativeDialogOpen
                && (!tile.geometry || (tile.geometry.x > -10000 && tile.geometry.y > -10000))
                ? tile.prop("blocks", []) : []
            function emitEvent(event) {
                peer.write(JSON.stringify(event) + "\n")
                peer.flush()
            }
            onUsableChanged: if (usable) {
                emitEvent({t: "open", type: "OverlayBarWindow", visible: true, win: panel.win.winId,
                           control: mic.objectName, width: mic.width, height: mic.height})
                emitEvent({t: "ready"})
            }
            onRecordingChanged: if (recording)
                emitEvent({t: "prop", name: "mic-recording", value: true})
            onReplyChanged: if (hello && tile && reply.length > 0) {
                emitEvent({t: "open", type: "TileWindow", visible: true, win: tile.winId})
                emitEvent({t: "prop", win: tile.winId, name: "blocks", value: reply})
            }
            parser: SplitParser {
                onRead: function (line) {
                    const msg = JSON.parse(line)
                    if (msg.t === "hello") peer.hello = true
                    else if (msg.t === "call" && peer.usable && msg.win === panel.win.winId) {
                        if (msg.name === "ptt-mic-pressed") peer.mic.begin(0)
                        else if (msg.name === "ptt-mic-released") peer.mic.release()
                        else if (msg.name === "quit-confirm") {
                            root.stopping = true
                            panel.fire(msg.name)
                        }
                    }
                }
            }
        }
    }
}
