# Trash and history

Kiwibi keeps what you need to go back: the **trash** returns what was deleted by mistake, the **settings history** says who changed what, and the **sign-in log** says who came in.

> These three pages are for the **super administrator** and **administrators** (for their places).

## The trash

Deleting a **device**, a **place**, an **alert rule**, a **scenario** or a **schedule** moves it to the trash. It stays there for **30 days**, then it's deleted for good.

Right after the deletion, a message offers **Undo** for a few seconds.

After that, open **Manage**, then **Trash** in the menu. The number next to it says how many items it holds.

- **Restore** puts the item back. A device comes back with **its history**, and its board reconnects **without a new key**. Its place comes back with it.
- A rule, scenario or schedule whose device or place is still in the trash can't come back before it.
- **Delete permanently** (the cross) and **Empty the trash** ask for your password. An administrator only empties what concerns their places.
- Three days before a device is deleted, the super administrator gets an email (**Trash** category, see Emails and notifications).

While a device is in the trash, its board can no longer connect, and its readings, log and photos are hidden everywhere.

> **Not** moved to the trash, and deleted right away: users, photos, the profile photo, wall screens, webhooks and the whole account.

## Settings history

The **History** page lists every change to the account's settings: who, when, and the **old → new** value.

- Subjects tracked: account, places, devices, members, alert rules, scenarios, schedules, webhooks, wall screens, AI keys, support access.
- The **Subject** filter and the **period** narrow the list; **Show all** clears them.
- The author can be a person, Kiwa ("via Kiwa", when you accepted a suggestion), the Kiwibi team during support access, or Kiwibi itself.
- A secret or key never appears: only "•".
- An administrator only sees what touches their places; never the account, AI keys or support access.
- The history is kept for **12 months**.

A device's page also has its own history: **Log** section, **Settings** tab.

Your personal settings (notifications, quiet hours, language…) aren't recorded: they concern only you.

## The sign-in log

The **Sign-ins** page lists sign-ins to the account: date, person, result (**Succeeded**, **Wrong password**, **Wrong second code**…), IP address, browser and approximate location. The location is estimated from the IP address: it can be far from the real one.

- Search finds a name or an email address; the **Result** filter separates successful sign-ins from refused ones.
- An administrator sees the sign-ins of people who share one of their places.
- The log is kept for **12 months**.

Everyone also sees their open browsers in **My account**, and gets an email when they sign in from a browser and country never seen together.

## Next

- Users and roles
- My data and help
