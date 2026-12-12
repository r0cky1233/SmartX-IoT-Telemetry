# Smart-X IoT Ecosystem - Summary of Updates (Parts 1, 2, and 3)

## Lecturer Feedback Addressed from Part 1
* **Sensor Registration Security:** Implemented multi-part form data validation and secure file upload handling (`SecureUploads/`) for custom node configuration files.
* **Operator Overloading:** Added explicit vector operator overloading `+` and `-` inside `PowerMeterReading.cs` for automated base-load versus current-load electrical delta calculations.
* **Recursive Validation:** Enhanced `TreeValidator.cs` using recursive depth traversal to validate multi-tier site deployment topologies.

## Lecturer Feedback Addressed from Part 2
* **Queue Concurrency:** Refactored streaming background workers (`TelemetryProcessorWorker.cs`) to ensure thread-safe queue draining and priority queue handling for critical sensor threshold breaches.
* **Command History & Undo Stack:** Integrated standard `Stack<T>` data structures into `TelemetryEngine.cs` to enable reliable rollback/undo of single and bulk device override commands.
* **Duplicate Alert Suppression:** Incorporated `HashSet<T>` active error tracking to prevent redundant alert logging for disconnected nodes or recurring critical threshold spikes.

## New Features Implemented in Part 3 (Final PoE)
* **AVL Tree Historical Indexing:** Integrated a self-balancing AVL Tree (`HistoricalTelemetryAVLTree.cs`) to achieve $O(\log N)$ insertions and fast $O(\log N + K)$ range queries on timestamped historical telemetry.
* **Mesh Network Graph & Traversals:** Implemented an adjacency list-based graph (`MeshNetworkGraph.cs`) supporting BFS subnet discovery and Prim's Minimum Spanning Tree (MST) calculation for power-efficient packet routing.
* **Full-Stack UI & API Integration:** Created new Web API endpoints (`MeshTopologyController.cs`) and frontend dashboard panels (`index.html` / `app.js`) to render mesh topology nodes, edges, MST paths, and AVL tree query results seamlessly.