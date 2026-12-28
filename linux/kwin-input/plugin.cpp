// SPDX-License-Identifier: GPL-2.0-or-later
#include "event_buffer.h"

#include <kwin/input.h>
#include <kwin/input_event.h>
#include <kwin/input_event_spy.h>
#include <kwin/plugin.h>
#include <kwin/wayland_server.h>

#include <QDBusConnection>
#include <QDBusContext>
#include <QDBusError>
#include <QDBusMessage>
#include <QElapsedTimer>
#include <Qt>

namespace
{
constexpr auto BusPath = "/org/catcursor/Input";
constexpr auto LeaseMilliseconds = 750;

unsigned int buttons(Qt::MouseButtons value)
{
    return (value.testFlag(Qt::LeftButton) ? 1u : 0u)
        | (value.testFlag(Qt::MiddleButton) ? 2u : 0u)
        | (value.testFlag(Qt::RightButton) ? 4u : 0u);
}
}

namespace KWin
{
class CatCursorInput final : public Plugin, public InputEventSpy, protected QDBusContext
{
    Q_OBJECT
    Q_CLASSINFO("D-Bus Interface", "org.catcursor.Input1")

public:
    CatCursorInput()
    {
        // Only an observer: no filters, input grabs, injection or event replay.
        m_registered = QDBusConnection::sessionBus().registerObject(
            QString::fromLatin1(BusPath), this, QDBusConnection::ExportScriptableSlots);
        if (m_registered) {
            input()->installInputEventSpy(this);
            connect(waylandServer(), &WaylandServer::lockStateChanged, this,
                    [this]() { reset(); });
        }
    }

    ~CatCursorInput() override
    {
        if (m_registered) {
            QDBusConnection::sessionBus().unregisterObject(QString::fromLatin1(BusPath));
        }
        // InputEventSpy destructor unregisters itself from KWin.
    }

    bool registered() const { return m_registered; }

    void pointerButton(PointerButtonEvent *event) override
    {
        if (collecting() && event->state == PointerButtonState::Pressed)
            m_events.press(buttons(event->button));
    }

    void pointerAxis(PointerAxisEvent *event) override
    {
        // Wheel and touchpad scrolling, vertical or horizontal. Ignore stop events.
        if (collecting() && (event->delta != 0 || event->deltaV120 != 0))
            m_events.scroll();
    }

public Q_SLOTS:
    Q_SCRIPTABLE uint TakeEvents()
    {
        if (!calledFromDBus())
            return 0;
        if (locked()) {
            reset();
            return 0;
        }
        const QString sender = message().service();
        if (sender.isEmpty() || !sender.startsWith(QLatin1Char(':')))
            return 0;
        if (!collecting()) {
            reset();
            m_reader = sender;
        } else if (m_reader != sender) {
            sendErrorReply(QDBusError::AccessDenied, QStringLiteral("Cat Cursor already has an active reader"));
            return 0;
        }
        m_lease.start();
        return m_events.take(buttons(input()->qtButtonStates()));
    }

    Q_SCRIPTABLE void Release()
    {
        if (calledFromDBus() && message().service() == m_reader)
            reset();
    }

private:
    bool locked() const
    {
        return !waylandServer() || waylandServer()->isScreenLocked();
    }
    bool collecting() const
    {
        return !locked() && !m_reader.isEmpty() && m_lease.isValid()
            && m_lease.elapsed() < LeaseMilliseconds;
    }
    void reset()
    {
        m_reader.clear();
        m_lease.invalidate();
        m_events.clear();
    }

    bool m_registered = false;
    QString m_reader;
    QElapsedTimer m_lease;
    EventBuffer m_events;
};

class CatCursorInputFactory final : public PluginFactory
{
    Q_OBJECT
    Q_PLUGIN_METADATA(IID PluginFactory_iid FILE "metadata.json")
    Q_INTERFACES(KWin::PluginFactory)
public:
    std::unique_ptr<Plugin> create() const override
    {
        if (!waylandServer() || !input())
            return {};
        auto plugin = std::make_unique<CatCursorInput>();
        if (!plugin->registered())
            return {};
        return plugin;
    }
};
}

#include "plugin.moc"
