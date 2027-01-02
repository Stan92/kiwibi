# Adding an off-the-shelf sensor

A sensor bought in a store can send its measurements to Kiwibi, with nothing to program. It then becomes a device like any other: charts, alerts, scenarios.

Do you have **Zigbee** devices instead? See Connecting Zigbee2MQTT. **LoRaWAN** sensors? See Linking a LoRaWAN server.

## What you need

A sensor that can send its data **over MQTT, with an encrypted connection (TLS)**, or **to a web address (HTTPS)**. Its manual or its app will say so. Without one of the two, it cannot connect.

You need to be an administrator, and your Kiwibi must accept off-the-shelf sensors. The **An off-the-shelf sensor** choice only appears in that case.

## 1. Create its access

1. In **Devices**, choose **Add**, then **An off-the-shelf sensor**.
2. Give it a name and a place.
3. Kiwibi shows four values: server, port, username and password. Copy them into the sensor's app, in its MQTT section.
4. In that section, choose the encrypted connection (TLS), **with certificate verification**.

> The password is shown only once. If you lose it, replace it with **Change password**. It works for this sensor only: a sensor that is stolen or sold gives access to nothing else.

**Does it send to a web address instead?** Choose **Web address (HTTPS)** at the top of the window. The username and password are the same. Copy the address, and choose the **POST** method and **Basic** authentication. This also works for a script, Home Assistant or Node-RED. The window gives you a line to paste into a computer, to try it.

**Does it only have one field, for an address?** That is the case for Shelly devices, with their “actions”. In the same window, open **Does it only ask for an address?**, then **Create the address**. Kiwibi gives you an address that contains a key: copy it, and add your values at the end, for example `?temperature=21.4&humidity=48`. An example is given for a Shelly Plus H&T.

> This address is a secret, shown only once. Anyone who knows it can send readings in place of this sensor, and nothing else. To change or remove it: the sensor's ⋮ menu, **Address with a key**. The password itself doesn't change.

Don't see this choice? Your Kiwibi only accepts MQTT.

A battery-powered sensor can take several minutes to speak. Press its button to wake it up. No need to wait in front of the screen: its messages are kept for 7 days.

## 2. Say what its messages mean

Every brand writes in its own way. So Kiwibi shows what it received, and asks you once what it is.

1. In **Devices**, open **To identify**.
2. Choose **Identify** next to the sensor.
3. For each value, say what it measures. Kiwibi suggests an answer when it can guess, and tells you when it is not sure.
4. Leave out whatever you don't need.
5. Look at the preview, then save.

**Does it write the time of its reading?** Say that this value is **The time of the reading**: anything it sends late then finds its right place on the chart, up to 30 days back.

For the next identical sensor, these settings are suggested right away. If it sends nothing more than the other one, **Accept** is enough.

## Several identical sensors

Installing ten of them, or fifty? Kiwibi groups the ones that look alike: same model reported by the same server, or same values.

1. Under **To identify**, choose **Identify all 12 together** (the number varies).
2. Say just once what each value means. The examples come from different sensors. Then **Continue**.
3. Check the list: next to each sensor, what Kiwibi really reads. The pencil changes its name or its place.
4. Save.

A sensor that sends one more value than the others, such as a plugged-in probe, comes first, cleared, with the reason: better to identify it separately. A cleared sensor stays under **To identify**.

## Correct it later

On the sensor's page, **More actions**, then **What its values mean**. The change applies to **this sensor only**, or to **all those of the same model** that still have the same settings. Those you adjusted separately don't change.

**The sensor hasn't arrived yet?** Paste a sample message found in its manual: it is read as if the sensor had sent it.

## Control a plug

A **Shelly** or **Tasmota** plug can also be turned on and off from Kiwibi. At first it only sends its measurements: you are the one who allows it, plug by plug.

1. In **To identify**, keep the value that says whether it is running.
2. Open its page, **States** tab, then choose **Allow control**.
3. The plug reconnects by itself. A switch appears under **Commands**.

> **Don't allow it for anything that must never lose power**: a freezer, a heater, a medical device.

The plug is then controlled like any other, including in scenarios, scenes and scheduled commands. Kiwibi says a command is done when the plug announces its new state, and not before.

To go back: **More actions**, then **Stop controlling**. Its measurements keep coming in.

No button? Kiwibi can't control this model, or the “running” value was left out.

## Silent, not offline

A battery-powered sensor sleeps most of the time, and does not say when it stops. Kiwibi calls it **silent** when it has sent nothing for a while. You can set this delay on its page. An “offline” alert is then sent, if you have one.

## If nothing arrives

- **The password**: copy it without spaces, or change it.
- **TLS**: without an encrypted connection, the sensor is refused.
- **The port**: the one given by Kiwibi, not 1883.
- **Raw data**: some sensors send data with no names or text. Kiwibi cannot read it yet.

## Next

- The device page
- Alerts
- Connecting Zigbee2MQTT
