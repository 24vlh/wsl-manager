# SSH keys and servers

With a key Linux reaches GitHub and your servers without a password. Open the page **SSH**, or press the key in the row of a Linux. Every login of every Linux has keys of its own. Above the lists you choose whose keys you see.

## Begin

**Set up everything in one go** makes a key, tells GitHub about it, signs your commits and tries all of it at the end. If you have a key already, **Bring in a key…** copies it from Windows, from another Linux or from a file. The original stays where it is.

## The two halves of a key

The **public** half is no secret. GitHub and servers get it. The **private** half stays in Linux, and its passphrase protects it. Give the private half to nobody.

## When Linux asks for the passphrase

**How it opens…** in the menu of a key decides it: ready after every start, in the first window, at the first use, or every time. A key that is ready by itself has its passphrase kept in the same Linux. It is encrypted, but whoever can use your Windows account can then use the key too.

## Servers

**Add a server…** gives a server a short name. Then `ssh` and that name are enough. You can paste a whole ssh line, and the fields fill themselves. At the first time compare the fingerprint with the one from your provider. When it changes later, ask whoever looks after the server before you go on.

## Tunnels

1. **Reach something behind the server** brings a database or a site there to a port of this PC.
2. **Show something of mine on the server** does the opposite.
3. **Browse through the server** makes a proxy for your browser.

A tunnel can start with Linux. It keeps Linux running while it runs.

## When something doesn't work

**Test access** at a server and **Test everything** under GitHub say which part fails. **Repair…** makes a missing public half again and closes a key that others could read. Before a key is removed, the app shows what stops working.
