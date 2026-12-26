# Backup and restore

Pack this computer's app settings into one archive and put them back on another computer.

## Back up (old computer)

Open “Backup & Restore” and choose “Start a backup”:

1. **Choose what**: only apps found on this computer are listed. Add or drag in your own files and folders.
2. **Choose where**: `Documents\OwO Backup` by default; a cloud or USB folder is easier to carry. Scheduling is optional.
3. **Back up**: you get one zip file.

## Restore (new computer)

Choose “Start restoring”: pick the archive, check what is new and what would be overwritten, untick what you do not want, restore. Close the affected apps first. Originals are saved, so the last restore can be undone.

## The data of OwO! Win Deployer itself

Choose “Settings”, “Pets” and “Connections” separately. Restoring them takes effect after a restart of the app and can be undone. If this computer already has pets, you are asked which ones to keep. Widget positions and install paths are not carried to another computer.

## Keys and passwords

Masked by default; restoring keeps the values the target computer already has. To take private keys along, tick the option under “Advanced”; the archive is **not encrypted**. Users of the FTP server also keep their passwords only with this option; otherwise set them again. AI agent logins are never backed up, so sign in again.

## Command line

`export` / `apply-config` still capture and apply the `configs/` folder, for those who version configs in a private Git repository. `save --push` / `sync`, `catalog/hosts.json`, `lock` + `apply --locked` and `migrate --export / --import` are unchanged. Check `git status` before pushing.

## SSH keys and remote deploy

Under Tools → “SSH & Remote Deploy”: create an ed25519 key for this computer (the private key stays here), or deploy to another computer over SSH.
