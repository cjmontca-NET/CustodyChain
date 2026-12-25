// SPDX-License-Identifier: MIT
pragma solidity ^0.8.28;

import {Test} from "forge-std/Test.sol";
import {Deploy} from "../script/Deploy.s.sol";
import {EvidenceAnchor} from "../src/EvidenceAnchor.sol";

contract DeployTest is Test {
    function test_Run_DefaultsAdminAndAnchorerToDeployer() public {
        Deploy script = new Deploy();
        EvidenceAnchor anchor = script.run();
        // Without --private-key the script broadcasts from forge's default sender.
        assertTrue(anchor.hasRole(anchor.DEFAULT_ADMIN_ROLE(), DEFAULT_SENDER));
        assertTrue(anchor.hasRole(anchor.ANCHORER_ROLE(), DEFAULT_SENDER));
    }

    function test_Run_UsesAdminAndAnchorerFromEnvironment() public {
        address admin = makeAddr("admin");
        address anchorer = makeAddr("anchorer");
        vm.setEnv("ADMIN", vm.toString(admin));
        vm.setEnv("ANCHORER", vm.toString(anchorer));

        EvidenceAnchor anchor = new Deploy().run();

        assertTrue(anchor.hasRole(anchor.DEFAULT_ADMIN_ROLE(), admin));
        assertTrue(anchor.hasRole(anchor.ANCHORER_ROLE(), anchorer));
        assertFalse(anchor.hasRole(anchor.ANCHORER_ROLE(), DEFAULT_SENDER));
    }
}
