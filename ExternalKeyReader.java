import com.sun.jdi.*;
import java.util.*;

// Runs in its own Java process. Reads the registered keys and requests the client's normal shutdown.
class ExternalKeyReader {
    private record Layout(String client, String singleton, String options, String screen, String overlay, String level,
                          String language, String bindings, String id, String key, String name, String running) {}

    private static Value field(ObjectReference object, String name) {
        return object.getValue(object.referenceType().fieldByName(name));
    }

    public static void main(String[] args) throws Exception {
        var layout = switch (args[1]) {
            case "Fabric" -> new Layout("net.minecraft.class_310", "field_1700", "field_1690", "field_1755",
                "field_18175", "field_1687", "field_1883", "field_1839", "field_1660", "field_1655", "field_1663", "field_1698");
            case "Forge" -> new Layout("net.minecraft.client.Minecraft", "f_90981_", "f_91066_", "f_91080_",
                "f_91081_", "f_91073_", "f_92075_", "f_92059_", "f_90813_", "f_90816_", "f_84853_", "f_91019_");
            case "NeoForge" -> new Layout("net.minecraft.client.Minecraft", "instance", "options", "screen",
                "overlay", "level", "languageCode", "keyMappings", "name", "key", "name", "running");
            default -> throw new IllegalArgumentException("Unsupported loader");
        };
        if (System.in.read() != '\n') throw new IllegalStateException("Client initialization was not released");
        var connector = Bootstrap.virtualMachineManager().attachingConnectors().stream()
            .filter(candidate -> candidate.name().equals("com.sun.jdi.SocketAttach")).findFirst().orElseThrow();
        var arguments = connector.defaultArguments();
        arguments.get("hostname").setValue("127.0.0.1");
        arguments.get("port").setValue(args[0]);
        arguments.get("timeout").setValue("15000");
        var vm = connector.attach(arguments);
        boolean shutdownRequested = false;
        try {
            int readyChecks = 0;
            for (int attempt = 0; attempt < 600; attempt++) {
                var types = vm.classesByName(layout.client());
                if (types.size() == 1 && types.getFirst().isPrepared()) {
                    var type = types.getFirst();
                    var client = (ObjectReference) type.getValue(type.fieldByName(layout.singleton()));
                    if (client != null && field(client, layout.level()) != null)
                        throw new IllegalStateException("The client entered a world before registering the key snapshot");
                    var ready = client != null && field(client, layout.screen()) != null && field(client, layout.overlay()) == null;
                    readyChecks = ready ? readyChecks + 1 : 0;
                    if (readyChecks >= 4) {
                        dump((ObjectReference) field(client, layout.options()), layout);
                        System.out.flush();
                        // Vanilla stop() sets this flag and the render loop runs normal shutdown.
                        shutdownRequested = true;
                        client.setValue(type.fieldByName(layout.running()), vm.mirrorOf(false));
                        return;
                    }
                }
                Thread.sleep(250);
            }
            throw new IllegalStateException("Client initialization timed out");
        } catch (VMDisconnectedException error) {
            if (!shutdownRequested) throw error;
        } finally {
            try { vm.dispose(); }
            catch (VMDisconnectedException ignored) { }
        }
    }

    private static void dump(ObjectReference options, Layout layout) {
        var bindings = (ArrayReference) field(options, layout.bindings());
        var language = (StringReference) field(options, layout.language());
        Map<String, String> keys = new LinkedHashMap<>();
        for (var value : bindings.getValues()) {
            var binding = (ObjectReference) value;
            var id = (StringReference) field(binding, layout.id());
            var key = (ObjectReference) field(binding, layout.key());
            var name = ((StringReference) field(key, layout.name())).value();
            var modifier = binding.referenceType().fieldByName("keyModifier");
            if (modifier != null && binding.getValue(modifier) instanceof ObjectReference entry) {
                var enumType = entry.virtualMachine().classesByName("java.lang.Enum").getFirst();
                var suffix = ((StringReference) entry.getValue(enumType.fieldByName("name"))).value();
                if (!suffix.equals("NONE")) name += ":" + suffix;
            }
            keys.put("key_" + id.value(), name);
        }
        System.out.println("lang:" + language.value());
        keys.forEach((id, key) -> System.out.println(id + ":" + key));
    }
}
