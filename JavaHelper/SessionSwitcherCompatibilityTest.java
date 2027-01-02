package com.lunarcookies;

import java.lang.reflect.Field;
import java.lang.reflect.Method;
import java.util.Optional;
import java.util.UUID;

/**
 * Dependency-free ABI and menu tests for switch, restore and server join.
 * Compile with SessionSwitcher and the test-only PolyPlus lobby fixture.
 */
public final class SessionSwitcherCompatibilityTest {
    public static final class LegacySession {
        final String name;
        final String uuid;
        final String token;
        final String type;

        public LegacySession(String name, String uuid, String token, String type) {
            this.name = name;
            this.uuid = uuid;
            this.token = token;
            this.type = type;
        }

        public String getUsername() { return name; }
        public String getAccessToken() { return token; }
    }

    public static final class ModernSession {
        final String name;
        final UUID uuid;
        final String token;
        final Optional<String> xuid;
        final Optional<String> clientId;

        public ModernSession(
                String name,
                UUID uuid,
                String token,
                Optional<String> xuid,
                Optional<String> clientId) {
            this.name = name;
            this.uuid = uuid;
            this.token = token;
            this.xuid = xuid;
            this.clientId = clientId;
        }

        public String getName() { return name; }
        public UUID getProfileId() { return uuid; }
        public String getAccessToken() { return token; }
    }

    public static final class ForgeSrgSession {
        final String name;
        final String uuid;
        final String token;
        final String type;

        public ForgeSrgSession(String name, String uuid, String token, String type) {
            this.name = name;
            this.uuid = uuid;
            this.token = token;
            this.type = type;
        }

        public String func_111285_a() { return name; }
        public String func_148254_d() { return token; }
        public String func_148255_b() { return uuid; }
    }

    public static final class Notch189Session {
        final String name;
        final String uuid;
        final String token;
        final String type;

        public Notch189Session(String name, String uuid, String token, String type) {
            this.name = name;
            this.uuid = uuid;
            this.token = token;
            this.type = type;
        }

        public String c() { return name; }
        public String d() { return token; }
        public String b() { return uuid; }
    }

    public static final class MockForgeMinecraft {
        private ForgeSrgSession field_71449_j;
    }

    public static final class MockNotchMinecraft {
        private Notch189Session ae;
    }

    private SessionSwitcherCompatibilityTest() {}

    public static void main(String[] args) throws Exception {
        Method create = SessionSwitcher.class.getDeclaredMethod(
                "createSession", String.class, String.class, String.class);
        create.setAccessible(true);
        Field sessionClass = SessionSwitcher.class.getDeclaredField("sessionClass");
        sessionClass.setAccessible(true);
        Method looksLikeSession = SessionSwitcher.class.getDeclaredMethod(
                "looksLikeSessionClass", Class.class);
        looksLikeSession.setAccessible(true);
        Method findNamedSession = SessionSwitcher.class.getDeclaredMethod(
                "findNamedSessionField", Class.class);
        findNamedSession.setAccessible(true);

        String compactUuid = "12345678123456781234567812345678";

        // Validate Forge SRG session
        require(Boolean.TRUE.equals(looksLikeSession.invoke(null, ForgeSrgSession.class)),
                "Forge SRG session structural validation");
        sessionClass.set(null, ForgeSrgSession.class);
        ForgeSrgSession srg = (ForgeSrgSession) create.invoke(
                null, "SrgUser", compactUuid, "srg-token");
        require("SrgUser".equals(srg.name), "Forge SRG username");
        require(compactUuid.equals(srg.uuid), "Forge SRG UUID");
        require("srg-token".equals(srg.token), "Forge SRG token");
        require("mojang".equals(srg.type), "Forge SRG account type");

        // Validate 1.8.9 Notch session
        require(Boolean.TRUE.equals(looksLikeSession.invoke(null, Notch189Session.class)),
                "1.8.9 Notch session structural validation");
        sessionClass.set(null, Notch189Session.class);
        Notch189Session notch = (Notch189Session) create.invoke(
                null, "NotchUser", compactUuid, "notch-token");
        require("NotchUser".equals(notch.name), "Notch username");
        require(compactUuid.equals(notch.uuid), "Notch UUID");
        require("notch-token".equals(notch.token), "Notch token");
        require("mojang".equals(notch.type), "Notch account type");

        // Validate named field discovery on Forge & Notch Minecraft owners
        Field srgField = (Field) findNamedSession.invoke(null, MockForgeMinecraft.class);
        require(srgField != null && "field_71449_j".equals(srgField.getName()),
                "find field_71449_j on mock Forge Minecraft");

        Field notchField = (Field) findNamedSession.invoke(null, MockNotchMinecraft.class);
        require(notchField != null && "ae".equals(notchField.getName()),
                "find ae on mock Notch Minecraft");

        sessionClass.set(null, LegacySession.class);
        LegacySession legacy = (LegacySession) create.invoke(
                null, "LegacyUser", compactUuid, "legacy-token");
        require("LegacyUser".equals(legacy.name), "legacy username");
        require(compactUuid.equals(legacy.uuid), "legacy UUID");
        require("legacy-token".equals(legacy.token), "legacy token");
        require("mojang".equals(legacy.type), "legacy account type");

        sessionClass.set(null, ModernSession.class);
        ModernSession modern = (ModernSession) create.invoke(
                null, "ModernUser", compactUuid, "modern-token");
        require("ModernUser".equals(modern.name), "modern username");
        require("12345678-1234-5678-1234-567812345678".equals(modern.uuid.toString()),
                "modern UUID normalization");
        require("modern-token".equals(modern.token), "modern token");
        require(!modern.xuid.isPresent() && !modern.clientId.isPresent(),
                "modern optional identifiers");

        String invalidHost = SessionSwitcher.joinServer(" ", 25565);
        require(invalidHost.startsWith("error:invalid_address"), "blank host rejected");
        String invalidPort = SessionSwitcher.joinServer("localhost", 0);
        require(invalidPort.startsWith("error:invalid_address"), "port 0 rejected");
        String missingClient = SessionSwitcher.joinServer("localhost", 25565);
        require(missingClient.startsWith("error:"), "join without Minecraft fails closed");
        require(!missingClient.startsWith("error:invalid_address"),
                "uninitialized client is not reported as a bad address");

        testOneClient(compactUuid);
        System.out.println("SessionSwitcher compatibility tests passed.");
    }

    public static class MockScreen {}

    public static final class OrnitheSession {
        private final String username, id, access;

        public OrnitheSession(String name, String uuid, String token, String type) {
            username = name;
            id = uuid;
            access = token;
        }

        public String m_46001946() { return username; }
        public String m_27174212() { return id; }
        public String m_50076801() { return access; }
    }

    public static final class OrnitheMinecraft {
        static final OrnitheMinecraft INSTANCE = new OrnitheMinecraft();
        private final OrnitheSession f_69329575 = new OrnitheSession("Original", "original-id", "0", "mojang");
        private Object f_28396371;
        private Object f_26407825;
        private MockScreen f_70816363 = new MockScreen();
        int scheduled;

        public void m_78135006(Runnable action) { scheduled++; action.run(); }
        public void m_52715402(MockScreen screen) { f_70816363 = screen; }
    }

    public static final class OrnitheConnectScreen extends MockScreen {
        final MockScreen parent;

        public OrnitheConnectScreen(MockScreen parent, OrnitheMinecraft mc, String host, int port) {
            this.parent = parent;
        }
    }

    public static final class ModernGui {
        final MockScreen menu = new org.polyfrost.polyplus.client.gui.PolyPlusLobbyScreen();
        public MockScreen screen() { return menu; }
    }

    public static final class UnrelatedScreen {}

    public static final class ModernMinecraft {
        static final ModernMinecraft INSTANCE = new ModernMinecraft();
        private final ModernSession user = new ModernSession("Original", UUID.randomUUID(), "0",
                Optional.empty(), Optional.empty());
        public final UnrelatedScreen overlay = new UnrelatedScreen();
        public final ModernGui gui = new ModernGui();
        Object level, player;
        boolean renderingLobby;
        boolean joining;
        Runnable rejected;

        public void execute(Runnable action) {
            if (renderingLobby) {
                level = player = null; // PolyPlus restores the previous state between frames.
                renderingLobby = false;
            }
            if (joining) {
                level = new Object();
                joining = false;
            }
            if (rejected != null) {
                rejected = action;
                throw new IllegalStateException("scheduler unavailable");
            }
            action.run();
        }
    }

    public static final class ServerAddress {
        final String value;
        private ServerAddress(String value, int port, Object properties) { this.value = value; }
        public static ServerAddress parseString(String value) { return new ServerAddress(value, 0, null); }
    }

    public static final class ServerData {
        enum Type { OTHER }
        public ServerData(String name, String address, Type type) {}
    }

    public static final class ModernConnectScreen {
        static MockScreen parent;
        static String address;
        public static void startConnecting(MockScreen screen, ModernMinecraft mc, ServerAddress server,
                                           ServerData data, boolean quickPlay, Object transfer) {
            parent = screen;
            address = server.value;
        }
    }

    private static void testOneClient(String id) {
        OrnitheMinecraft legacy = OrnitheMinecraft.INSTANCE;
        SessionSwitcher.hint(OrnitheMinecraft.class.getName(), null);
        SessionSwitcher.hintConnect(OrnitheConnectScreen.class.getName(), null, null);
        require("ok".equals(SessionSwitcher.init()), "Ornithe init");
        require(SessionSwitcher.getSessionInfo().startsWith("ok|Original|original-id|false|"), "Ornithe getters");
        legacy.f_28396371 = new Object();
        require("error:in_world".equals(SessionSwitcher.setSession("Test", id, "0")), "Ornithe player guard");
        legacy.f_28396371 = null;
        legacy.f_26407825 = new Object();
        require("error:in_world".equals(SessionSwitcher.restoreSession()), "Ornithe world guard");
        legacy.f_26407825 = null;
        require("ok:Test".equals(SessionSwitcher.setSession("Test", id, "0")), "Ornithe switch");
        require(legacy.scheduled == 1, "Ornithe scheduler");
        require("ok:Original".equals(SessionSwitcher.restoreSession()), "Ornithe restore");
        MockScreen menu = legacy.f_70816363;
        require(SessionSwitcher.joinServer("example.invalid", 25565).startsWith("ok:"), "Ornithe join");
        require(((OrnitheConnectScreen) legacy.f_70816363).parent == menu, "Ornithe return screen");

        ModernMinecraft modern = ModernMinecraft.INSTANCE;
        SessionSwitcher.hint(ModernMinecraft.class.getName(), null);
        SessionSwitcher.hintConnect(ModernConnectScreen.class.getName(), null, null);
        require("ok".equals(SessionSwitcher.init()), "26.x init");
        modern.player = modern.level = new Object();
        require("error:in_world".equals(SessionSwitcher.setSession("Test", id, "0")), "real world in lobby");
        modern.renderingLobby = true;
        require(SessionSwitcher.getSessionInfo().contains("|false|true|"), "lobby render is temporary");
        modern.player = modern.level = new Object();
        modern.renderingLobby = true;
        require("ok:Test".equals(SessionSwitcher.setSession("Test", id, "0")), "26.x switch during lobby render");
        modern.player = modern.level = new Object();
        modern.renderingLobby = true;
        require("ok:Original".equals(SessionSwitcher.restoreSession()), "26.x restore during lobby render");
        modern.joining = true;
        require("error:in_world".equals(SessionSwitcher.setSession("Test", id, "0")), "world opened before task");
        modern.level = null;
        require("ok:Test".equals(SessionSwitcher.setSession("Test", id, "0")), "26.x switch");
        require(SessionSwitcher.getSessionInfo().startsWith("ok|Test|12345678-1234-5678-1234-567812345678|"),
                "26.x profile ID");
        require("ok:Original".equals(SessionSwitcher.restoreSession()), "26.x restore");
        require(SessionSwitcher.joinServer("example.invalid", 25566).startsWith("ok:"), "26.4.1 join");
        require(ModernConnectScreen.parent == modern.gui.menu, "26.x gui.screen() return screen");
        require("example.invalid:25566".equals(ModernConnectScreen.address), "26.4.1 address parser");
        modern.rejected = () -> {};
        require("error:game_thread_timeout".equals(SessionSwitcher.setSession("Late", id, "0")),
                "failed scheduler blocks mutation");
        modern.rejected.run();
        require(SessionSwitcher.getSessionInfo().startsWith("ok|Original|"), "cancelled task cannot run later");
        require("error:Lunar Client cosmetics unavailable".equals(SessionSwitcher.patchCosmetics()),
                "non-Lunar cosmetics fail closed");
    }

    private static void require(boolean condition, String label) {
        if (!condition) throw new AssertionError(label);
    }
}
