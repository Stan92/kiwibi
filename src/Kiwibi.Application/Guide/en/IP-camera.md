# Connecting an IP camera

An off-the-shelf camera can send its photos to Kiwibi: someone walks past it, and the photo arrives on your phone.

It can't talk to Kiwibi on its own. A small program, the **gateway**, links the two. It runs in your home, on a Raspberry Pi or a computer that is always on.

```mermaid
flowchart LR
  camera["Camera"] -- "video and detections" --> gateway["Gateway<br/>(Raspberry Pi)"]
  gateway -- "photos, encrypted link" --> kiwibi["Kiwibi"]
```

**The video stays in your home**: only photos go to Kiwibi, unless you turn on live view. The gateway opens no port to the Internet.

> **The easiest way**: in Kiwibi, open **Help**, then **IP camera**. The guide takes you step by step, with each command to copy. This page gives all the details.

## What you need

- A camera that offers **ONVIF** and **RTSP**, two languages many cameras share. The gateway was tested with a **Reolink E1 Pro**. Another brand may need one more setting (see below).
- A **64-bit Raspberry Pi** (Pi 4 or newer), or a computer, with [Docker](https://docs.docker.com/engine/install/).
- The camera and the gateway on the same network.

## 1. Prepare the camera

First set up the camera with its brand's app.

1. Give it a **password** you use nowhere else.
2. Turn on **RTSP** and **ONVIF**. In the Reolink app, they are in the camera's settings, under the advanced network settings, in the server settings.
3. In your router, **reserve its address** (DHCP section, "static lease"). Otherwise it may change, and the gateway can no longer find it.

Write the address down, for example `192.168.1.50`.

## 2. Create the device in Kiwibi

1. In **Devices**, choose **Add a device**.
2. Give it a name, "Entrance camera", and its place.
3. Copy the **connection code**. It is shown only once; if you lose it, replace it with **Change the key**, in the device's **More actions**.

## 3. Prepare the gateway

On the Raspberry Pi:

```
mkdir -p ~/gateway
cd ~/gateway
U=https://raw.githubusercontent.com/Stan92/kiwibi/main
curl -fsSL $U/deploy/gateway/compose.yaml -o compose.yaml
curl -fsSL $U/deploy/gateway/.env.example -o .env
chmod 600 .env
nano .env
```

Fill in the values, keeping the quotes:

| Setting | What to enter |
|---|---|
| `CAMERA_ADDRESS` | the camera's address |
| `CAMERA_USER` | its account, often `admin` |
| `CAMERA_PASSWORD` | its password |
| `KIWIBI_CODE` | the connection code, which starts with `mqtts://` |

In `nano`, Ctrl+O then Enter saves, Ctrl+X quits.

> This file holds the camera's password and the device's key: don't share it.

## 4. Start it

```
docker compose up -d
docker compose logs -f
```

At startup, a Raspberry Pi may say **Your kernel does not support memory limit capabilities**: it's harmless, the gateway works without that limit.

The log is in French. Three lines mean all is well: **Relié à Kiwibi** (connected to Kiwibi), **La caméra annonce ses événements** (the camera reports its events) and **Vidéo de la caméra reçue** (video received). Ctrl+C leaves the log without stopping the gateway. It starts again by itself when the Raspberry Pi restarts.

In Kiwibi, the device goes **online**.

## 5. Try it

On the device page, choose **Take a photo**: it arrives in **Photos**. Then walk past the camera.

| Setting | What it does |
|---|---|
| **Photos sent** | **Person detected** (at first), **Any motion** or **None** |
| **Shortest time between two photos** | Prevents bursts: from 5 to 600 seconds |

- The camera itself recognizes a person, and it can be wrong.
- The gateway picks the best picture as the person passes: the photo may arrive a few seconds later.
- With **None**, a person is still reported, without a photo.
- To be notified, add an alert rule: **Something happens**, then **Person detected**.
- Detections are confidential at first: Kiwa doesn't read them, unless you allow it in the **Description** tab.

> Tell the people being filmed, and don't film the street or the neighbors: rules apply, depending on the country.

## 6. Watch live

If your Kiwibi offers live view, the camera's page has a **Live** tab. It is off at first.

1. An administrator of the place chooses **Turn on live view** and confirms with their password.
2. Anyone with access to that place can then choose **Watch live**.

| Button | What it does |
|---|---|
| **Smooth** | A smaller picture, for phones and slow networks |
| **High definition** | The full picture; Wi-Fi is best |
| **Photo** | Takes a photo, kept in **Photos** (administrators) |
| **Full screen**, **Stop** | |

- **Nothing is recorded**, and nothing leaves your home while nobody is watching. There is no sound.
- You see how many people are watching, and the **Log** notes each viewing: who, when, for how long.
- After 5 minutes, Kiwibi asks whether you are still watching. A session lasts 30 minutes at most; just start it again.
- The video is encrypted between your home and the server, then between the server and your screen. The server itself can see it.
- It needs gateway 1.1.0 or newer (see below).

Hosting Kiwibi yourself? Installing the video server is described in [deploy/README.md](https://github.com/Stan92/kiwibi/blob/main/deploy/README.md), under "Direct des caméras" (in French).

## 7. Pause it

To keep the camera from recording anything while you are home, or at certain times, choose **Adjust** in the monitoring box on its page (administrators). This works for any camera, not only an IP camera.

1. **It always watches in mode**: Away, Vacation, Night. The mode takes priority over the hours: when you leave, it goes back to watching. This choice only appears if the place uses house modes.
2. **The rest of the time**: it watches, it is paused, or it is **paused at certain times**.
3. For certain times, choose the days, the start and the end. A period can end the next day; you can add up to six.
4. **When you leave, it resumes**: 2 minutes after by default, time to get out without being photographed.

While paused:

- Kiwibi keeps no motion, no person and none of their photos, and no alert or scenario is triggered;
- a requested photo and live view still work;
- the camera itself is not turned off: its photos still reach the server, which discards them without keeping them.

The **Log** notes each pause and each time it resumes.

## Update it

```
cd ~/gateway
docker compose pull
docker compose up -d
```

## If it doesn't work

| In the log | What to check |
|---|---|
| **laissée de côté** (camera skipped) | A setting is missing in `.env`; the line says which one. |
| **Liaison avec Kiwibi impossible** (can't reach Kiwibi) | The connection code, or Internet access. |
| **Événements de la caméra indisponibles** (no events) | The camera's address and password, and ONVIF turned on. |
| **Vidéo de la caméra illisible** (no video) | RTSP turned on, and the password. |

After a change in `.env`, run `docker compose up -d` again.

**Is the picture mirrored?** Change it in the camera's own app, in its display settings: the gateway passes on the picture as it receives it.

**Only one gateway per device**: before starting one elsewhere with the same code, stop the first with `docker compose down`.

## A camera from another brand

If no image arrives, the path of its video probably differs from Reolink's. Look in its manual for the RTSP address of the light stream ("substream"), then add its path in `compose.yaml`, under `environment`:

```yaml
      Kiwibi__Cameras__0__VideoPath: path/of/the/stream
```

The ports are set in `.env`: `CAMERA_ONVIF_PORT` (8000 at first) and `CAMERA_RTSP_PORT` (554).

## Next

- The device page
- Alerts
- Why is my board offline?
