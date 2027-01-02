# Connecting Zigbee2MQTT

Zigbee2MQTT is free software that lets Zigbee devices of every brand talk together. If it already runs at your place, its devices join Kiwibi, and you control them from here.

```mermaid
flowchart LR
  lamp["Lamps, plugs, sensors"] -- "Zigbee" --> z2m["Zigbee2MQTT<br/>(at your place)"]
  z2m -- "encrypted connection" --> kiwibi["Kiwibi"]
```

**No port to open on your router**: Zigbee2MQTT is the one calling Kiwibi.

You need to be an administrator, and your Kiwibi must accept off-the-shelf sensors. The **Zigbee2MQTT** choice only appears in that case.

## 1. Create the connection

1. In **Devices**, choose **Add**, then **Zigbee2MQTT**.
2. Give it a name and a place.
3. Kiwibi prepares a text to copy. Choose your setup above it.

> This text contains a password, shown only once. If you lose it, replace it from the Zigbee2MQTT page in Kiwibi.

### Zigbee2MQTT only

Choose this if nothing else uses Zigbee2MQTT at your place.

1. Open the `configuration.yaml` file of Zigbee2MQTT.
2. Replace its `mqtt` section with the text from Kiwibi.
3. Restart Zigbee2MQTT.

### With Home Assistant

Home Assistant keeps all its devices: nothing changes in Zigbee2MQTT. The **Mosquitto** add-on passes everything on to Kiwibi.

1. Create the file `/share/mosquitto/kiwibi.conf` with the text from Kiwibi.
2. In the configuration of the Mosquitto add-on, set `active: true` under `customize`.
3. Restart the add-on.

If you changed the base topic of Zigbee2MQTT (`base_topic`), replace `zigbee2mqtt` with yours in the text.

## 2. Choose your devices

Closed the window too early? Choose **Add** again: Kiwibi offers to resume the link that never connected, with **Connect it**, instead of creating a second one.

As soon as Zigbee2MQTT connects, the list of its devices opens by itself.

1. Uncheck the ones you don't want.
2. Fix their name and room if needed.
3. Choose **Add**.

A device you add to Zigbee2MQTT later is announced at the top of **Devices**.

Kiwibi controls **neither locks nor alarms**, and does not add them.

## Using them

Lamps and plugs are controlled from their page, the home page, scenarios, scenes and scheduled commands.

Kiwibi calls a command done when the device reports its new state, not before. With no answer after 90 seconds, it tells you.

## If the Internet or Zigbee2MQTT stops

All its devices go offline together, and you get a single alert. Kiwibi can no longer control anything until it is back. Switches linked directly over Zigbee keep working.

| What you see | What to check |
|---|---|
| Zigbee2MQTT never connects | The whole text was copied, then Zigbee2MQTT restarted |
| A single device offline | Its battery, its plug, or a wall switch cutting its power |
| **No longer in Zigbee2MQTT** | It was removed there. Kiwibi keeps its history. |

## Next

- Arranging devices by room
- Lamps
- Adding an off-the-shelf sensor
