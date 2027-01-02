# When a Linux doesn't start

The list says which one and why, and the button beside it leads to the next step. Your files are on its disk and stay there.

## Look at everything at once

**Health** at the top checks WSL, the disks, the free space, the start, the login and the internet, one after the other. Each part that needs you says why and has the button that helps. The check starts one Linux and changes nothing.

## Its drive isn't connected

Connect the drive. The page notices it by itself, also when the drive has another letter now.

## Its disk was deleted

As long as it is in the recycle bin of Windows, it can come back. The app says so and opens the recycle bin. Restore it there, and it is in its place again. **Health** lists every disk in the recycle bin, and those that nobody can read, under **Disks that can't be used as they are**.

## Its drive is full

Make room on it, or move the Linux to another drive. **Make it smaller** gives back room that Linux no longer needs.

## It stops while it starts, or it doesn't answer

**Show why** says what Linux reports. **End it and start again** closes what is left of it and starts it anew. Programs that still run in it end too.

## It is of the old kind

WSL 1 kept Linux as a folder of files. **Convert it** gives it a disk like the others. That takes a few minutes, and your files stay as they are.

## Windows and Linux don't reach each other

**Health** names the network of WSL. When the usual one doesn't start, WSL takes a substitute, and some connections break. Choose **Repair the network…** there. Windows asks for your permission, starts its service for this network again, and everything that is open in Linux closes before. If the substitute stays, the app offers a restart of Windows. Choose **Restart**, not **Shut down**: with **Shut down** Windows keeps parts of itself for the next start.

## No Linux starts, or WSL is missing

In the menu above the list choose **WSL version and repair…**, then **Repair it…**. That puts WSL back as it was. Your Linux systems stay on their disks.

## Windows doesn't let this app into a folder

The protection of Windows against ransomware keeps some folders closed for programs that it doesn't know. The message leads to the page of Windows where you allow WSL Manager. Then try again.

## A Linux has become slow or messy

**Start afresh with your files…** in its menu makes a new Linux beside it. You choose which files and programs go along. The old one stays until you remove it.

## Nothing helps

[Go back to a backup](backup). If you ask somebody for help, make the file under **Settings**, **A file for whoever helps you**. It says what went wrong and holds none of your files.
