// SPDX-License-Identifier: MIT
pragma solidity ^0.8.28;

import {Test} from "forge-std/Test.sol";
import {Deploy} from "../script/Deploy.s.sol";
import {EvidenceAnchor} from "../src/EvidenceAnchor.sol";

contract DeployTest is Test {
    /// @dev One test, not two: `vm.setEnv` changes the environment of the whole forge process and tests run in
    ///      parallel, so a separate "defaults" test would randomly read the ADMIN / ANCHORER of the other one (or
    ///      those of the developer's shell, which is exactly what is exported when deploying for real).
    function test_Run_DefaultsToDeployerAndHonoursEnvironment() public {
        // Unset (empty counts as unset for the default).
        vm.setEnv("ADMIN", "");
        vm.setEnv("ANCHORER", "");
        EvidenceAnchor defaults = new Deploy().run();
        // Without --private-key the script broadcasts from forge's default sender.
        assertTrue(defaults.hasRole(defaults.DEFAULT_ADMIN_ROLE(), DEFAULT_SENDER));
        assertTrue(defaults.hasRole(defaults.ANCHORER_ROLE(), DEFAULT_SENDER));

        address admin = makeAddr("admin");
        address anchorer = makeAddr("anchorer");
        vm.setEnv("ADMIN", vm.toString(admin));
        vm.setEnv("ANCHORER", vm.toString(anchorer));
        EvidenceAnchor configured = new Deploy().run();

        assertTrue(configured.hasRole(configured.DEFAULT_ADMIN_ROLE(), admin));
        assertTrue(configured.hasRole(configured.ANCHORER_ROLE(), anchorer));
        assertFalse(configured.hasRole(configured.ANCHORER_ROLE(), DEFAULT_SENDER));
    }
}
