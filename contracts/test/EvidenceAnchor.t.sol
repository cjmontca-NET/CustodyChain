// SPDX-License-Identifier: MIT
pragma solidity ^0.8.28;

import {Test} from "forge-std/Test.sol";
import {IAccessControl} from "@openzeppelin/contracts/access/IAccessControl.sol";
import {EvidenceAnchor} from "../src/EvidenceAnchor.sol";
import {MerkleBuilder} from "./MerkleBuilder.sol";

contract EvidenceAnchorTest is Test {
    event RootAnchored(
        uint256 indexed batchId,
        bytes32 indexed merkleRoot,
        uint64 fromSeq,
        uint64 toSeq,
        uint256 timestamp
    );

    EvidenceAnchor internal anchor;
    address internal admin = makeAddr("admin");
    address internal anchorer = makeAddr("anchorer");
    address internal stranger = makeAddr("stranger");

    bytes32 internal constant ROOT = keccak256("root");

    function setUp() public {
        anchor = new EvidenceAnchor(admin, anchorer);
    }

    // ---------------------------------------------------------------- roles

    function test_Constructor_AssignsRoles() public view {
        assertTrue(anchor.hasRole(anchor.DEFAULT_ADMIN_ROLE(), admin));
        assertTrue(anchor.hasRole(anchor.ANCHORER_ROLE(), anchorer));
        assertFalse(anchor.hasRole(anchor.ANCHORER_ROLE(), admin));
        assertEq(anchor.lastBatchId(), 0);
        assertEq(anchor.lastToSeq(), 0);
    }

    function test_Constructor_ZeroAnchorerGrantsNoRole() public {
        EvidenceAnchor a = new EvidenceAnchor(admin, address(0));
        assertFalse(a.hasRole(a.ANCHORER_ROLE(), address(0)));
        assertTrue(a.hasRole(a.DEFAULT_ADMIN_ROLE(), admin));
    }

    function test_Anchor_RevertsForStranger() public {
        bytes32 role = anchor.ANCHORER_ROLE();
        vm.expectRevert(
            abi.encodeWithSelector(
                IAccessControl.AccessControlUnauthorizedAccount.selector, stranger, role
            )
        );
        vm.prank(stranger);
        anchor.anchor(1, ROOT, 1, 10);
    }

    function test_Anchor_RevertsForAdminWithoutAnchorerRole() public {
        bytes32 role = anchor.ANCHORER_ROLE();
        vm.expectRevert(
            abi.encodeWithSelector(
                IAccessControl.AccessControlUnauthorizedAccount.selector, admin, role
            )
        );
        vm.prank(admin);
        anchor.anchor(1, ROOT, 1, 10);
    }

    function test_Admin_CanGrantAndRevokeAnchorer() public {
        bytes32 role = anchor.ANCHORER_ROLE();
        vm.prank(admin);
        anchor.grantRole(role, stranger);
        vm.prank(stranger);
        anchor.anchor(1, ROOT, 1, 10);

        vm.prank(admin);
        anchor.revokeRole(role, stranger);
        vm.expectRevert();
        vm.prank(stranger);
        anchor.anchor(2, ROOT, 11, 20);
    }

    // --------------------------------------------------------------- anchor

    function test_Anchor_StoresRootAndEmitsEvent() public {
        vm.warp(1_800_000_000);
        vm.expectEmit(true, true, false, true, address(anchor));
        emit RootAnchored(1, ROOT, 1, 10, 1_800_000_000);
        vm.prank(anchorer);
        anchor.anchor(1, ROOT, 1, 10);

        (bytes32 root, uint64 fromSeq, uint64 toSeq, uint256 timestamp) = anchor.getRoot(1);
        assertEq(root, ROOT);
        assertEq(fromSeq, 1);
        assertEq(toSeq, 10);
        assertEq(timestamp, 1_800_000_000);
        assertEq(anchor.lastBatchId(), 1);
        assertEq(anchor.lastToSeq(), 10);
    }

    function test_Anchor_AllowsGapsInBatchIdsAndSequences() public {
        vm.startPrank(anchorer);
        anchor.anchor(1, ROOT, 1, 10);
        anchor.anchor(5, keccak256("two"), 20, 30);
        vm.stopPrank();
        assertEq(anchor.lastBatchId(), 5);
        (bytes32 root,,,) = anchor.getRoot(5);
        assertEq(root, keccak256("two"));
    }

    function test_Anchor_AllowsSingleEventBatch() public {
        vm.prank(anchorer);
        anchor.anchor(1, ROOT, 7, 7);
        (, uint64 fromSeq, uint64 toSeq,) = anchor.getRoot(1);
        assertEq(fromSeq, 7);
        assertEq(toSeq, 7);
    }

    function test_Anchor_RevertsOnEmptyRoot() public {
        vm.expectRevert(EvidenceAnchor.EmptyRoot.selector);
        vm.prank(anchorer);
        anchor.anchor(1, bytes32(0), 1, 10);
    }

    function test_Anchor_RevertsOnZeroFromSeq() public {
        vm.expectRevert(abi.encodeWithSelector(EvidenceAnchor.InvalidRange.selector, 0, 10));
        vm.prank(anchorer);
        anchor.anchor(1, ROOT, 0, 10);
    }

    function test_Anchor_RevertsWhenFromAfterTo() public {
        vm.expectRevert(abi.encodeWithSelector(EvidenceAnchor.InvalidRange.selector, 11, 10));
        vm.prank(anchorer);
        anchor.anchor(1, ROOT, 11, 10);
    }

    function test_Anchor_CannotOverwriteBatch() public {
        vm.startPrank(anchorer);
        anchor.anchor(1, ROOT, 1, 10);
        vm.expectRevert(abi.encodeWithSelector(EvidenceAnchor.BatchIdNotIncreasing.selector, 1, 1));
        anchor.anchor(1, keccak256("other"), 11, 20);
        vm.stopPrank();

        (bytes32 root,,,) = anchor.getRoot(1);
        assertEq(root, ROOT);
    }

    function test_Anchor_RevertsOnLowerBatchId() public {
        vm.startPrank(anchorer);
        anchor.anchor(5, ROOT, 1, 10);
        vm.expectRevert(abi.encodeWithSelector(EvidenceAnchor.BatchIdNotIncreasing.selector, 4, 5));
        anchor.anchor(4, keccak256("other"), 11, 20);
        vm.stopPrank();
    }

    function test_Anchor_RevertsOnBatchIdZero() public {
        vm.expectRevert(abi.encodeWithSelector(EvidenceAnchor.BatchIdNotIncreasing.selector, 0, 0));
        vm.prank(anchorer);
        anchor.anchor(0, ROOT, 1, 10);
    }

    function test_Anchor_RevertsOnOverlappingRange() public {
        vm.startPrank(anchorer);
        anchor.anchor(1, ROOT, 1, 10);
        vm.expectRevert(
            abi.encodeWithSelector(EvidenceAnchor.RangeOverlapsPreviousBatch.selector, 10, 10)
        );
        anchor.anchor(2, keccak256("other"), 10, 20);
        vm.stopPrank();
    }

    function testFuzz_Anchor_ConsecutiveBatchesKeepInvariants(
        uint256 id1,
        uint256 id2,
        uint64 from1,
        uint64 len1,
        uint64 gap,
        uint64 len2
    ) public {
        from1 = uint64(bound(from1, 1, type(uint32).max));
        len1 = uint64(bound(len1, 0, type(uint32).max));
        gap = uint64(bound(gap, 1, type(uint32).max));
        len2 = uint64(bound(len2, 0, type(uint32).max));
        id1 = bound(id1, 1, type(uint128).max);
        id2 = id1 + 1 + bound(id2, 0, type(uint64).max);

        uint64 to1 = from1 + len1;
        uint64 from2 = to1 + gap;
        uint64 to2 = from2 + len2;

        vm.startPrank(anchorer);
        anchor.anchor(id1, keccak256("a"), from1, to1);
        anchor.anchor(id2, keccak256("b"), from2, to2);
        vm.stopPrank();

        assertEq(anchor.lastBatchId(), id2);
        assertEq(anchor.lastToSeq(), to2);
        (bytes32 r1, uint64 f1, uint64 t1,) = anchor.getRoot(id1);
        assertEq(r1, keccak256("a"));
        assertEq(f1, from1);
        assertEq(t1, to1);
    }

    function testFuzz_Anchor_RejectsNonIncreasingId(uint256 first, uint256 second) public {
        first = bound(first, 1, type(uint256).max);
        second = bound(second, 0, first);
        vm.startPrank(anchorer);
        anchor.anchor(first, ROOT, 1, 5);
        vm.expectRevert(
            abi.encodeWithSelector(EvidenceAnchor.BatchIdNotIncreasing.selector, second, first)
        );
        anchor.anchor(second, keccak256("x"), 6, 9);
        vm.stopPrank();
    }

    // ---------------------------------------------------------------- reads

    function test_GetRoot_RevertsForUnknownBatch() public {
        vm.expectRevert(abi.encodeWithSelector(EvidenceAnchor.BatchNotFound.selector, 42));
        anchor.getRoot(42);
    }

    function test_Verify_RevertsForUnknownBatch() public {
        vm.expectRevert(abi.encodeWithSelector(EvidenceAnchor.BatchNotFound.selector, 42));
        anchor.verify(42, ROOT, new bytes32[](0));
    }

    // --------------------------------------------------------------- leaves

    /// @dev Cross-language vector: the C# implementation of phase 4 must produce the same leaf.
    function test_LeafOf_KnownVector() public view {
        bytes32 eventHash = bytes32(uint256(1));
        assertEq(
            anchor.leafOf(eventHash),
            0xb5d9d894133a730aa651ef62d26b0ffa846233c74177a591a4a896adfda97d22
        );
    }

    function testFuzz_LeafOf_MatchesConvention(bytes32 eventHash) public view {
        assertEq(
            anchor.leafOf(eventHash), keccak256(bytes.concat(keccak256(abi.encode(eventHash))))
        );
    }

    // --------------------------------------------------------------- verify

    function _leaves(uint256 n, uint256 seed) internal view returns (bytes32[] memory leaves) {
        leaves = new bytes32[](n);
        for (uint256 i; i < n; ++i) {
            leaves[i] = anchor.leafOf(keccak256(abi.encode(seed, i)));
        }
    }

    function _anchorTree(bytes32[] memory leaves) internal returns (bytes32 root) {
        root = MerkleBuilder.root(leaves);
        vm.prank(anchorer);
        anchor.anchor(1, root, 1, uint64(leaves.length));
    }

    function test_Verify_SingleLeafWithEmptyProof() public {
        bytes32[] memory leaves = _leaves(1, 0);
        _anchorTree(leaves);
        assertTrue(anchor.verify(1, leaves[0], new bytes32[](0)));
    }

    function test_Verify_EveryLeafOfOddAndEvenTrees() public {
        for (uint256 n = 1; n <= 9; ++n) {
            anchor = new EvidenceAnchor(admin, anchorer);
            bytes32[] memory leaves = _leaves(n, n);
            _anchorTree(leaves);
            for (uint256 i; i < n; ++i) {
                assertTrue(anchor.verify(1, leaves[i], MerkleBuilder.proof(leaves, i)));
            }
        }
    }

    function test_Verify_RejectsWrongLeaf() public {
        bytes32[] memory leaves = _leaves(5, 1);
        _anchorTree(leaves);
        bytes32[] memory proof = MerkleBuilder.proof(leaves, 2);
        assertFalse(anchor.verify(1, anchor.leafOf(keccak256("forged")), proof));
    }

    function test_Verify_RejectsProofOfAnotherLeaf() public {
        bytes32[] memory leaves = _leaves(5, 1);
        _anchorTree(leaves);
        assertFalse(anchor.verify(1, leaves[0], MerkleBuilder.proof(leaves, 3)));
    }

    function test_Verify_RejectsTamperedProof() public {
        bytes32[] memory leaves = _leaves(6, 1);
        _anchorTree(leaves);
        bytes32[] memory proof = MerkleBuilder.proof(leaves, 4);
        proof[0] = bytes32(uint256(proof[0]) ^ 1);
        assertFalse(anchor.verify(1, leaves[4], proof));
    }

    function test_Verify_RejectsRawEventHashWithoutLeafEncoding() public {
        bytes32 eventHash = keccak256("event");
        bytes32[] memory leaves = new bytes32[](1);
        leaves[0] = anchor.leafOf(eventHash);
        _anchorTree(leaves);
        assertFalse(anchor.verify(1, eventHash, new bytes32[](0)));
        assertTrue(anchor.verify(1, anchor.leafOf(eventHash), new bytes32[](0)));
    }

    function test_Verify_ChecksAgainstTheRequestedBatch() public {
        bytes32[] memory a = _leaves(3, 10);
        bytes32[] memory b = _leaves(3, 20);
        vm.startPrank(anchorer);
        anchor.anchor(1, MerkleBuilder.root(a), 1, 3);
        anchor.anchor(2, MerkleBuilder.root(b), 4, 6);
        vm.stopPrank();

        assertTrue(anchor.verify(1, a[1], MerkleBuilder.proof(a, 1)));
        assertTrue(anchor.verify(2, b[1], MerkleBuilder.proof(b, 1)));
        assertFalse(anchor.verify(2, a[1], MerkleBuilder.proof(a, 1)));
    }

    function testFuzz_Verify_AnyLeafOfAnyTree(uint8 size, uint256 seed, uint8 pick) public {
        uint256 n = bound(size, 1, 64);
        uint256 index = bound(pick, 0, n - 1);
        bytes32[] memory leaves = _leaves(n, seed);
        _anchorTree(leaves);

        bytes32[] memory proof = MerkleBuilder.proof(leaves, index);
        assertTrue(anchor.verify(1, leaves[index], proof));
        assertFalse(anchor.verify(1, anchor.leafOf(keccak256(abi.encode(seed, "no"))), proof));
    }
}
