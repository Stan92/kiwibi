# Integrations

Kiwibi can open your readings to a spreadsheet or a program (**read access**), notify your other tools (n8n, Make, Zapier, Home Assistant, your own program…) through **webhooks**, and answer questions from an AI app such as Claude through **MCP**.

## Getting your readings from Excel, Power BI or a program

A **read access** gives your tool its own key. It gets your readings, your faults and the list of your devices, and **can't change anything**. Your workbook updates from your tool, with no new export to make.

> Read accesses are set up in **Integrations** (menu, under **Manage**), by the **super administrator** and **administrators** (for their places). At most 10 accesses per account.

### Creating an access

1. In **Integrations**, on the **Read access** card, choose **Create an access**.
2. Give it a **name** ("Accounting spreadsheet").
3. **Places to include**: none ticked = the whole account, future places included (super administrator only).
4. **Last day (optional)**: if empty, it works until you remove it.
5. Type your password, then **Create**.

Kiwibi then shows the **key** and the steps to follow. Keep the key like a password: **it won't be shown again**. If you lose it, remove the access and create another one.

### In Excel

1. On the **Data** tab, click **From Web**, and paste the address given by Kiwibi.
2. Choose **Basic** on the left, not "Anonymous".
3. User name: `kiwibi`. Password: the key.
4. **Connect**, then **Load**.

To update the figures: **Refresh**. Excel keeps the key on your computer, not in the file: someone else who opens the workbook sees the figures already read, but can't refresh them without the key.

### Choosing what is read

The window gives one address for **readings**, one for **faults** and one for **devices**. You can add to it:

| Add | Effect |
|---|---|
| `days=30` | The last days, today included (366 at most) |
| `from=2026-12-01&to=2026-12-31` | A period, instead of `days` |
| `detail=hour`, `day` or `minute` | One row per hour, per day, or every reading kept (31 days at most) |
| `measure=temperature` | A single kind of reading |
| `device=…` | A single device, by its identifier (`deviceId`) |
| `format=csv` or `json` | A table, or JSON (the default) |
| `decimal=comma` | "21,5" instead of "21.5", for an Excel that uses decimal commas |

Column names are in English and don't change, whatever your language.

### From a program

The key goes in the header, never in the address:

```
curl -H "Authorization: Bearer YOUR_KEY" "https://app.kiwibi.com/api/data/v1/measures?days=7"
```

At most 30 requests per minute, and one million rows per request.

### What is never given

- Anything marked **confidential**, photos, positions and people's names.
- Places the person who created the access no longer sees. If they no longer manage the account, the access stops.

The list shows who created each access and when it was last used. **Remove** (**⋮** button) cuts it off right away.

## Webhooks

A webhook is an address your tool gives you. When something happens, Kiwibi calls it with a **signed** JSON message.

> Webhooks are set up in **Integrations** (menu, under **Manage**), by the **super administrator** and **administrators** (for their places). At most 10 webhooks per account.

### Adding a webhook

1. In **Integrations**, choose **Add a webhook**.
2. Give it a **name** ("My n8n", "Home Assistant"…).
3. Paste the **address to call**, given by your tool. It must start with `https://` and be reachable from the Internet: Kiwibi refuses local network addresses.
4. Tick **Send when**:
   - **An alert opens** / **An alert closes**;
   - **A device reports an event** (you can choose which ones);
   - **A device comes online** / **A device goes offline**;
   - **A command finishes**;
   - **A reading arrives** (you can choose which ones, and **at most once every** N minutes per device and per reading: the latest value is sent, the others wait).
5. **Followed places**: none ticked = the whole account, future places included (super administrator only). You can also limit it to certain devices.
6. **Token (optional)**: sent in the `Authorization: Bearer` header, for tools that check it (n8n: "Header Auth").
7. Choose **Add**.

Kiwibi then shows the webhook's **secret**, which signs every delivery. Keep it in your tool: **it won't be shown again**. **New secret** (the key) creates another one; the old one no longer signs anything.

### What your tool receives

A JSON `POST`, for example:

```json
{
  "version": 1,
  "id": "01a2a8c4-…",
  "type": "device.event",
  "at": "2026-12-24T09:12:03Z",
  "account": { "id": "…", "name": "Smith family" },
  "place": { "id": "…", "name": "Garage" },
  "device": { "id": "garage-door", "name": "Door", "category": "camera" },
  "data": { "code": "motion", "name": "Motion", "happenedAt": "2026-12-24T09:12:02Z" },
  "url": "https://app.kiwibi.com/devices/garage-door"
}
```

- `type` says what happened: `alert.opened`, `alert.closed`, `device.event`, `device.online`, `device.offline`, `command.done`, `measure.updated`, or `test` for a test.
- `id` stays the same on every retry of the same delivery: use it to drop duplicates.
- Codes are in English, names in the account's language.
- Whatever a board marks **confidential** is never sent.

The **Integrations** page explains, under **Connecting a tool**, how to receive it in n8n, Make, Zapier and Home Assistant.

### Checking the signature

Each delivery carries the `webhook-id`, `webhook-timestamp` and `webhook-signature` headers, in the **Standard Webhooks** format: libraries exist for most languages. By hand: HMAC-SHA256 of `id.timestamp.body` with the secret (without `whsec_`, base64-decoded), in base64, prefixed with `v1,`. A JavaScript example is on the page.

Your tool can't check a signature? It isn't required: the address itself stays secret.

### Tests, failures and pausing

These actions are in the webhook's **⋮** button.

- **Send a test** sends a `test` message.
- Without a `2xx` response within 15 seconds, Kiwibi retries after 5 s, 5 min, 30 min, 2 h, 5 h and 10 h.
- With no success for **24 hours**, or if the tool answers `410`, the webhook **pauses itself** ("Failing" state) and you're notified by email (**Integrations** category). **Resume** restarts it.
- You can also **pause** it yourself.
- **Log** shows deliveries from the **last 30 days**: the tool's response, duration, attempt number, and the content sent.

## Linking Kiwibi to an AI app

**Linked apps** let you ask about your devices from Claude, without giving Kiwibi an AI key. Kiwibi acts as an **MCP** server (the protocol these apps use to call outside tools).

- The app **reads** what you see, with your rights; it **can't change or command anything**. Devices closed to the assistant stay closed.
- It's **closed by default**. The super administrator chooses **Open to account users** in **My account**, **Apps and AI** section, **Linked apps** card. Each user then links their own. **Close for the whole account** cuts off every linked app right away.

### Linking Claude

1. In **My account**, **Apps and AI** section, copy the **address to give to Claude**.
2. In Claude, on the web: **Connectors**, then **Add custom connector**, and paste the address.
3. Kiwibi asks you to sign in and give your consent.

The card then lists your linked apps, with the date they were linked and last used; **Remove** cuts one off. An email tells you about each new link. Changing your password also signs out linked apps.

> Kiwibi accepts the apps its installation knows: Claude and Claude Code are set up by default. Another MCP app must be added by whoever installs Kiwibi (see the Installation section).

## Next

- Wall screens
- Kiwa, the assistant built into Kiwibi
- Emails and notifications
