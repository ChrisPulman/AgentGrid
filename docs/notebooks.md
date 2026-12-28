# Notebook review and execution

Open a local project in the Master, choose **Files**, open a Jupyter v4 `.ipynb` file and choose **Notebook**. Pick a cell to read its source and expand **Saved output** to inspect existing text. This does not start an interpreter. The Master treats cell source and output as text. It never activates notebook HTML, scripts, widgets or links. Use **Source** to edit the JSON.

## Choose a trusted execution environment

**Running a cell grants it the node account's operating-system permissions.** It can change files, start processes and use the network. A project folder sets the initial working directory and does not confine execution. Trust the project, interpreter, kernelspec, cell source and earlier session state before approving.

1. Choose an online project location in **Kernel and host settings**. The Master reads and saves the local notebook. The selected node runs the reviewed cell in its own project folder. Other files are not synchronized automatically.
2. The node owner must enable full permissions and grant this Master [terminal access to that exact project folder](project-terminals.md). This grant also permits interactive shells. Use it only with trusted Masters. Removing the grant stops notebook access.
3. Enter an absolute path to a Python interpreter on that node with `jupyter_client` installed. Enter an installed Jupyter kernel name. For Python, use `python3` with `ipykernel` installed in the chosen environment. The interpreter hosts an isolated Jupyter client. The selected kernelspec determines the program that executes cells. Remote kernel provisioners and interactive input prompts are unsupported.
4. Choose **Run cell…**. Review the node, directory, interpreter, kernel and complete code before approving **Run this cell**. Cancellation submits nothing. Notebook metadata cannot authorize a run or choose an executable.

## Review, save and stop

Every run asks for approval. One notebook preview keeps one kernel, so later cells can use variables from earlier runs. **Stop** interrupts execution by terminating the kernel and clearing its state. Stop first to change settings. Switching to source, reloading, saving, closing the tab or closing its workspace ends the kernel. Hiding the workspace or selecting another tab leaves it open.

Review the pending output before choosing **Apply result**. That operation stages the result and execution count for the selected cell. **Save** checks for conflicting disk changes and writes the local notebook. Applying an error records its text. Running another cell replaces the pending result. Leaving preview discards unapplied results. Existing output in other cells stays intact.

## Limits and recovery

The workspace file limit is 1 MiB. A notebook may contain up to 1,000 cells, with up to 128,000 characters of source and 256 saved outputs per cell. One run accepts up to 65,536 source characters. A node allows up to four simultaneous kernel sessions, subject to its current agent, CPU and memory limits. Stop and start a new session after 128 runs. To reject late retries, the node reserves session IDs until restart, with a maximum of 1,024 per node lifetime.

A run has a ten-minute deadline, including startup. The node checks active permissions and leases every five seconds. A running cell loses its lease after 60 seconds without a poll for that run. An idle kernel expires after 15 minutes. The Master does not automatically replay interrupted code.

Each execution returns bounded plain text from streams, text representations and errors. Output beyond 32,768 Unicode characters is truncated. These display limits do not cap memory consumed by the kernel or the Jupyter messaging layer. Interrupt a runaway cell with **Stop**. If the node cannot acknowledge shutdown, verify the node before assuming the process stopped.
