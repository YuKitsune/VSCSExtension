<h1 align="center">
  VSCS Extension for vatSys
</h1>

<h3 align="center">
  An improved VSCS panel for vatSys.

  [![GitHub Workflow Status](https://img.shields.io/github/actions/workflow/status/YuKitsune/VSCSExtension/build.yml?branch=main)](https://github.com/YuKitsune/VSCSExtension/actions/workflows/build.yml)
  [![License](https://img.shields.io/github/license/YuKitsune/VSCSExtension)](https://github.com/YuKitsune/VSCSExtension/blob/main/LICENSE)
  [![Latest Release](https://img.shields.io/github/v/release/YuKitsune/VSCSExtension?include_prereleases)](https://github.com/YuKitsune/VSCSExtension/releases)
  [![built with Fallout](https://img.shields.io/badge/built%20with-Fallout-F5C800?logo=data%3Aimage%2Fsvg%2Bxml%3Bbase64%2CPHN2ZyB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciIHZpZXdCb3g9IjAgMCAyNCAyNCI%2BPGNpcmNsZSBjeD0iMTIiIGN5PSIxMiIgcj0iMTIiIGZpbGw9IiNGNUM4MDAiLz48ZyBmaWxsPSIjMTExIj48Y2lyY2xlIGN4PSIxMiIgY3k9IjEyIiByPSIzLjEiLz48cGF0aCBkPSJNOS45OSA5LjAyQTMuNiAzLjYgMCAwIDEgMTQuMDEgOS4wMkwxOC40OSAyLjM4QTExLjYgMTEuNiAwIDAgMCA1LjUxIDIuMzhaTTE1LjU5IDExLjc1QTMuNiAzLjYgMCAwIDEgMTMuNTggMTUuMjRMMTcuMDkgMjIuNDNBMTEuNiAxMS42IDAgMCAwIDIzLjU3IDExLjE5Wk0xMC40MiAxNS4yNEEzLjYgMy42IDAgMCAxIDguNDEgMTEuNzVMMC40MyAxMS4xOUExMS42IDExLjYgMCAwIDAgNi45MSAyMi40M1oiLz48L2c%2BPC9zdmc%2B)](https://github.com/Fallout-build/Fallout)

  <img src="Screenshot.png" align="center" width="560">

</h3>

The VSCS Extension replaces the VSCS of vatSys.
It uses the frequencies, hotlines, and coldlines of vatSys, so you can use it with all vatSys profiles.

The extension also:

- Records the frequencies, so that you can replay the transmissions with **PLAY BACK** and **SAY AGAIN**.
- Lets you use the VSCS from a tablet or another computer on the same network.

## Installation

Download the latest version from the [releases page](https://github.com/YuKitsune/VSCSExtension/releases).
Each release has two files:

- `VSCSExtension.<version>.vsext`: The extension. Use this file if you have the vatSys Extension Host.
- `VSCSPlugin.<version>.zip`: The plugin. Use this file if you do not have the vatSys Extension Host.

> [!WARNING]
> Install the extension **or** the plugin. Do not install both.

> [!NOTE]
> The VSCS Extension records and replays transmissions in the same way as the Say Again plugin.
> If the Say Again plugin is installed, the VSCS Extension does not record the frequencies.
> Remove the Say Again plugin to use **PLAY BACK** and **SAY AGAIN** in the VSCS.

### As an extension (recommended)

1. Install the [vatSys Extension Host](https://github.com/YuKitsune/vatSysToolbox/tree/main/source/VatSysExtensionHost).
2. Download `VSCSExtension.<version>.vsext`.
3. Copy the file into the `Plugins` folder of your profile: `Documents\vatSys Files\Profiles\<profile name>\Plugins`.
4. Start vatSys, or select **Reload** in the Extension Manager if vatSys is open.

To update the extension, replace the `.vsext` file with the new one, then select **Reload** in the Extension Manager.

### As a plugin

1. Close vatSys.
2. Download `VSCSPlugin.<version>.zip`.
3. Extract the zip file into the `Plugins` folder of your profile: `Documents\vatSys Files\Profiles\<profile name>\Plugins\VSCSPlugin`.
4. In the `VSCSPlugin` folder, run `unblock-dlls.bat`. Windows blocks files that you download from the internet. This script unblocks them, so that vatSys can load them.
5. Start vatSys.

To update the plugin, close vatSys, and then do the steps again.

## User guide

To open the VSCS, select **Windows** > **VSCS Extension** in vatSys.
The VSCS of vatSys is hidden. To show it again, select **Windows** > **Default VSCS**.

### Adding frequencies

1. On the radio panel (on the left), select **+ Add**.
2. Select one or more stations from the lists:
    - **Your position**: The stations of your position.
    - **Profile**: All the sectors of the profile. To find a sector, type its callsign or its frequency.
    - **Additional**: The additional frequencies from the settings.
3. Select **Add**.

You can add more than the 8 frequencies that vatSys normally allows.

Select **Rx** to receive on a frequency, and **Tx** to transmit on it.
Hold **Tx** to momentarily transmit on that frequency.
To remove a frequency, select its name.

### Making a call

The hotlines and coldlines of your position are on the **COORD** tabs.

- To call a position, select its key.
- To end the call, select the key again.

You can also call a position that is not on the **COORD** tabs:

1. Select the telephone key (on the right).
2. Select **Dir.**, and find the position.
3. Select **Call**.

**Call List** shows the calls of this session. You can call a position again from the list.

### Receiving a call

An incoming call flashes on its key, and on an answer key in the call queue.
The first call in the queue is at the bottom.

- To answer a call, select its answer key or its key on the **COORD** tab.
- To end the call, select its key again.

The current call shows at the bottom of the call queue.

### Remote access

You can use the VSCS from a tablet or another computer on the same network as the vatSys computer.

1. In the VSCS on the vatSys computer, select the settings key (the wrench and screwdriver).
2. Select **Remote Control**.
3. Select **Allow remote control from another device**.
4. On the other device, scan the QR code with the camera. Or, select **Copy URL**, and open the URL in the browser of the other device.

To disconnect all other devices, clear **Allow remote control from another device**.
The QR code and the URL then stop working.

If the other device cannot connect, make sure that Windows Firewall lets vatSys accept connections on TCP port 9610.

## Support

If you find a problem, or you have a request, [open an issue](https://github.com/YuKitsune/VSCSExtension/issues).
