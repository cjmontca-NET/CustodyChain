// SPDX-License-Identifier: MIT
pragma solidity ^0.8.28;

import {AccessControl} from "@openzeppelin/contracts/access/AccessControl.sol";
import {MerkleProof} from "@openzeppelin/contracts/utils/cryptography/MerkleProof.sol";

/// @title EvidenceAnchor
/// @notice Anchors Merkle roots of custody-log batches so a third party can verify, without
///         trusting the operator, that a custody event existed at a given time and was not altered.
/// @dev Only 32-byte roots and sequence ranges are stored. No personal data and no evidence
///      content ever reach the chain. Leaves follow the OpenZeppelin double-hash convention:
///      `keccak256(bytes.concat(keccak256(abi.encode(eventHash))))` (see {leafOf}).
contract EvidenceAnchor is AccessControl {
    /// @notice Role allowed to anchor new batches.
    bytes32 public constant ANCHORER_ROLE = keccak256("ANCHORER_ROLE");

    /// @dev `root` fills one slot; the three remaining fields are packed into a second one.
    struct Batch {
        bytes32 root;
        uint64 fromSeq;
        uint64 toSeq;
        uint64 timestamp;
    }

    /// @notice Highest batch id anchored so far (0 when nothing was anchored).
    uint256 public lastBatchId;

    /// @notice Last custody sequence covered by the most recent batch (0 when nothing was anchored).
    uint64 public lastToSeq;

    mapping(uint256 batchId => Batch) private _batches;

    /// @notice Emitted when a batch root is anchored.
    event RootAnchored(
        uint256 indexed batchId,
        bytes32 indexed merkleRoot,
        uint64 fromSeq,
        uint64 toSeq,
        uint256 timestamp
    );

    /// @dev The Merkle root of a batch cannot be the zero hash (it marks "not anchored").
    error EmptyRoot();
    /// @dev `fromSeq` must be greater than zero and not greater than `toSeq`.
    error InvalidRange(uint64 fromSeq, uint64 toSeq);
    /// @dev Batch ids must be strictly increasing.
    error BatchIdNotIncreasing(uint256 batchId, uint256 lastBatchId);
    /// @dev A batch must start after the last sequence already anchored (no overlaps).
    error RangeOverlapsPreviousBatch(uint64 fromSeq, uint64 lastToSeq);
    /// @dev No root was anchored for this batch id.
    error BatchNotFound(uint256 batchId);

    /// @param admin Receives `DEFAULT_ADMIN_ROLE` (manages roles).
    /// @param anchorer Receives `ANCHORER_ROLE`; pass the zero address to grant it later.
    constructor(address admin, address anchorer) {
        _grantRole(DEFAULT_ADMIN_ROLE, admin);
        if (anchorer != address(0)) _grantRole(ANCHORER_ROLE, anchorer);
    }

    /// @notice Anchors the Merkle root of the custody events `fromSeq..toSeq`.
    /// @dev A root can never be overwritten: batch ids must be strictly increasing and the
    ///      sequence ranges of consecutive batches cannot overlap.
    /// @param batchId Identifier of the batch; greater than every previous one.
    /// @param merkleRoot Root of the Merkle tree built over the batch's event hashes.
    /// @param fromSeq First custody sequence in the batch (inclusive, at least 1).
    /// @param toSeq Last custody sequence in the batch (inclusive).
    function anchor(uint256 batchId, bytes32 merkleRoot, uint64 fromSeq, uint64 toSeq)
        external
        onlyRole(ANCHORER_ROLE)
    {
        if (merkleRoot == bytes32(0)) revert EmptyRoot();
        if (fromSeq == 0 || fromSeq > toSeq) revert InvalidRange(fromSeq, toSeq);
        if (batchId <= lastBatchId) revert BatchIdNotIncreasing(batchId, lastBatchId);
        if (fromSeq <= lastToSeq) revert RangeOverlapsPreviousBatch(fromSeq, lastToSeq);

        lastBatchId = batchId;
        lastToSeq = toSeq;
        _batches[batchId] = Batch(merkleRoot, fromSeq, toSeq, uint64(block.timestamp));

        emit RootAnchored(batchId, merkleRoot, fromSeq, toSeq, block.timestamp);
    }

    /// @notice Returns the anchored data of a batch.
    /// @param batchId Batch to read.
    /// @return root Merkle root.
    /// @return fromSeq First custody sequence covered.
    /// @return toSeq Last custody sequence covered.
    /// @return timestamp Block timestamp at which the root was anchored.
    function getRoot(uint256 batchId)
        external
        view
        returns (bytes32 root, uint64 fromSeq, uint64 toSeq, uint256 timestamp)
    {
        Batch memory batch = _batches[batchId];
        if (batch.root == bytes32(0)) revert BatchNotFound(batchId);
        return (batch.root, batch.fromSeq, batch.toSeq, batch.timestamp);
    }

    /// @notice Checks that `leaf` belongs to the tree anchored as `batchId`.
    /// @param batchId Batch to check against.
    /// @param leaf Leaf as produced by {leafOf}.
    /// @param proof Sibling hashes from the leaf up to the root (sorted-pair hashing).
    /// @return True when the proof is valid for the anchored root.
    function verify(uint256 batchId, bytes32 leaf, bytes32[] calldata proof)
        external
        view
        returns (bool)
    {
        bytes32 root = _batches[batchId].root;
        if (root == bytes32(0)) revert BatchNotFound(batchId);
        return MerkleProof.verifyCalldata(proof, root, leaf);
    }

    /// @notice Computes the Merkle leaf of a custody event hash.
    /// @dev Double hashing prevents a 64-byte internal node from being read as a leaf.
    /// @param eventHash SHA-256 hash of the custody event, as stored in the custody log.
    /// @return The leaf: `keccak256(bytes.concat(keccak256(abi.encode(eventHash))))`.
    function leafOf(bytes32 eventHash) public pure returns (bytes32) {
        return keccak256(bytes.concat(keccak256(abi.encode(eventHash))));
    }
}
