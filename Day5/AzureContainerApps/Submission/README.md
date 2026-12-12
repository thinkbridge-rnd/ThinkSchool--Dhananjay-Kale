## Exercise Submission

### 1. Azure CLI Commands

**Create the resource group:**

```powershell
az group create -n thinkschool-rg -l centralindia
```

**Create the Container Apps environment:**

```powershell
az containerapp env create -n thinkschool-env -g thinkschool-rg -l centralindia
```

**Retrieve the environment details in JSON format:**

```powershell
az containerapp env show -n thinkschool-env -g thinkschool-rg --output json
```

### 2. JSON Output

The actual JSON output returned by the `az containerapp env show` command is saved in:

[`environment.json`](./environment.json)

This file contains the environment configuration and Azure provisioning details returned by the command. The environment provisioning state was verified as `Succeeded`.

### 3. GitHub Submission Link

Repository: `thinkbridge-rnd/ThinkSchool--Dhananjay-Kale`

Task folder:

`Day5/AzureContainerApps/Submission/`

Branch: `day5-azure-container-apps`

The GitHub folder link will be added after pushing the branch to the ThinkBridge remote and creating the pull request targeting `practice`.