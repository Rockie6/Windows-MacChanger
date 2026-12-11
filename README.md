# Windows MacChanger

A small Windows app that changes the MAC address of a physical network adapter.
It sets the adapter's `NetworkAddress` value, restarts the adapter, and checks
that the new address actually stuck - instead of just claiming success.

- Only real, enabled adapters are listed (no virtual or disabled ones).
- `Generate Valid` makes a proper locally administered unicast address.
- `Revert Original` restores the burned-in MAC, or any override that was there
  before the app touched it.
- Named profiles are saved per Windows user in `%APPDATA%\MacChangerApp`.
- Creates a desktop shortcut on first run, so you don't have to dig the exe out again.
- The app self-elevates, so it asks for admin through the normal UAC prompt.

## Download

Grab the signed, self-contained exe from the [Releases](../../releases) page.
No .NET install is needed.

## Requirements

Windows 10 or 11 (64-bit). The app asks for admin through UAC.

## Signing

The exe is signed with a self-signed certificate; the private key stays out of
this repository. Run `trust-cert.ps1` from the release folder to trust the
publisher, or `untrust-cert.ps1` to remove it.

## Notes

- Some drivers ignore a software MAC override. The app reports when that
  happens and a reboot may be required.
- Windows' "Random hardware addresses" setting can override the MAC per network.
- Only change MAC addresses on hardware and networks you are allowed to.

## License

MIT - see [LICENSE](LICENSE).
