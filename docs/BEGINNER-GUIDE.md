# Your first project in COG

COG helps you set up a Windows computer and open the official Codex CLI in the folder you choose. You can do the following steps with buttons. Sign-in takes place through OpenAI.

## 1. Open COG

Choose **one** of the [Windows downloads](../README.md#choose-one-download). The single EXE includes the desktop runtime. Setup adds shortcuts. The ZIP runs after you extract the entire folder.

On the first start, wait for the local check. You can open Settings or choose **Continue without installing** while you decide.

![First start showing the installation choices](images/first-start.png)

| Your situation | Choose |
|---|---|
| Codex already works on this computer | **Use existing installations** |
| You only want to open Codex in a terminal | **Install Codex CLI** |
| You also want the adapter for compatible code editors | **Install complete Codex environment** |
| You want to choose individual tools | **Custom installation** |

Read the list of downloads, space estimate and destinations. Click **Approve and install** only when the list looks right. If Windows or a separate installer asks for approval, check the program and publisher before continuing. You can leave the window open while it downloads. **Cancel** stops a pending COG operation. Some external installers handle their own cancellation.

COG checks each installed program. A successful installation can still show that you need to sign in.

## 2. Sign in when needed

Open **Authentication → Verify status**. If the correct account is already signed in, continue to your project.

For a new sign-in, choose a method offered by Codex and select **Sign in with ChatGPT**. Follow the official page. If you choose a device code, keep the code private and enter it only on the official authorization page. After the browser finishes, return to COG and check the status again. See [sign-in help](DEVICE-AUTH.md).

## 3. Choose a folder

Use **Home → Browse** for an existing project. To start from an empty folder, open **Development → Create a new project**. Pick a location where you can save files. A separate folder for each project makes it easier to see what changed.

Use **Save as favorite** to keep a project on the list. **Forget folder** removes a recent entry from COG. It leaves the files on your computer.

## 4. Open Codex

Select **Open Codex CLI**. Review the project folder and access choices, then confirm. The next window is your official Codex terminal. Wait for its own instructions. Closing COG leaves that window running.

For a first task, try asking Codex to explain what is in the folder and propose a small change. Review its plan and any requests for permission. Your account and usage terms apply when you send a request.

Use **Resume session** to continue previous work. The CLI can show its own session picker. If the optional session list is unavailable, you can still open that picker on versions that support resume.

## 5. Prepare a programming environment

1. On Home, choose **Prepare my computer for programming**. Pick what you would like to build, such as **Python applications**.
2. Select **Prepare my computer**. COG compares the tools it found with the ones the goal needs.
3. Review any missing tools. If COG offers to install them, review the plan in Installation Center and approve the changes.
4. Accept the proposed checks to test the tools. For Python, the check runs a small calculation and checks the package manager.
5. Apply the profile to the current project and choose **Open Codex**. COG can use the tools in that project without changing every terminal on your computer.

![Real result of the Python checks in a disposable profile](images/python-results.png)

A goal can require an external installer, license, driver or physical device. COG shows which steps it can verify. If there is a warning, open [troubleshooting](TROUBLESHOOTING.md) or review the [development guide](UNIVERSAL-DEVELOPMENT-CENTER.md).

**If you get stuck**, use **Installation Center → Verify installation** first. Select **Repair Codex environment** to review a proposed fix. You can decline it or return to [recovery](RECOVERY.md). Keep your existing projects, Codex home and account files intact.
