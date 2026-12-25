// SPDX-License-Identifier: MIT
pragma solidity ^0.8.28;

import {Script, console} from "forge-std/Script.sol";
import {EvidenceAnchor} from "../src/EvidenceAnchor.sol";

/// @notice Deploys {EvidenceAnchor}.
/// @dev Environment variables:
///      - `ADMIN`    (optional) receives `DEFAULT_ADMIN_ROLE`; defaults to the deployer.
///      - `ANCHORER` (optional) receives `ANCHORER_ROLE`; defaults to the deployer.
///      The signing key is NEVER read here: pass it on the command line (`--private-key`,
///      `--account` or `--ledger`). Local Anvil, with its well-known dev key:
///
///          forge script script/Deploy.s.sol --rpc-url http://127.0.0.1:8545 --broadcast \
///              --private-key 0xac0974bec39a17e36ba4a6b4d238ff944bacb478cbed5efcae784d7bf4f2ff80
///
///      Public testnet: use `--rpc-url $ARBITRUM_SEPOLIA_RPC_URL --account <keystore>` and never
///      commit keys or RPC URLs that carry an API key.
contract Deploy is Script {
    function run() external returns (EvidenceAnchor deployed) {
        vm.startBroadcast();
        (, address deployer,) = vm.readCallers();
        deployed = deploy(vm.envOr("ADMIN", deployer), vm.envOr("ANCHORER", deployer));
        vm.stopBroadcast();

        console.log("EvidenceAnchor deployed at", address(deployed));
    }

    /// @dev Split out so tests can call it without broadcasting.
    function deploy(address admin, address anchorer) public returns (EvidenceAnchor) {
        return new EvidenceAnchor(admin, anchorer);
    }
}
